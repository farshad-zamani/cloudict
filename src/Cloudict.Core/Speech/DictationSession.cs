using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cloudict.Abstractions;
using Cloudict.Services;

namespace Cloudict.Speech
{
    /// <summary>
    /// Turns what Google Translate hears into typed output.
    ///
    /// <para>This is the timing-sensitive heart of Cloudict, and every delay in it exists for a
    /// reason found the hard way. Google Translate keeps <em>revising</em> the words it has already
    /// shown while the user carries on speaking, so text cannot simply be forwarded as it appears:
    /// the session waits before starting (<see cref="AppSettings.TransferStartDelayMs"/>), paces
    /// itself word by word (<see cref="AppSettings.WordByWordDelayMs"/>), and after a silence
    /// flushes what is pending and restarts the microphone so the page's buffer never grows long
    /// enough to be rewritten wholesale.</para>
    ///
    /// <para>It was previously spread through the WPF window, tangled with dispatcher calls and text
    /// boxes. The logic is ported here unchanged — including the subtleties noted inline — so that
    /// one implementation serves every platform. Only the edges moved: keystrokes go through
    /// <see cref="ITextInjector"/>, buffered words through <see cref="IDictationOutput"/>, and
    /// status through events carrying localization keys.</para>
    /// </summary>
    public sealed class DictationSession : IDisposable
    {
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.Compiled);

        private readonly ISpeechEngine _engine;
        private readonly ITextInjector _injector;
        private readonly Func<AppSettings> _settings;
        private readonly IDictationOutput _output;

        private readonly object _gate = new object();

        private CancellationTokenSource _cancellation;
        private Task _pollLoop;
        private Task _transferLoop;
        private long _lastHealthCheck;
        private int _microphoneMisses;
        private bool _microphoneFailed;

        /// <summary>
        /// Recoveries from a broken recognition session since the page last produced new text. A
        /// connection that is really down fails every time; after <see cref="MaxFaultRecoveries"/>
        /// the session stops and says so instead of restarting forever.
        /// </summary>
        private int _faultRecoveries;
        internal const int MaxFaultRecoveries = 4;

        // --- recognition state -------------------------------------------------------------
        private readonly List<string> _allWords = new List<string>();
        private int _lastProcessedWordIndex = -1;
        private string _lastRecognizedText = string.Empty;
        private bool _hasRecognizedText;
        private bool _transferStarted;
        private bool _initialDelayCompleted;
        private DateTime _firstTextDetectedTime;
        private DateTime _lastTextUpdateTime;

        /// <summary>
        /// Set once a real word has reached the target since the last reset. Without it an idle
        /// pause would trigger a "reset" that re-sent text already typed — the phantom-reset bug.
        /// </summary>
        private bool _wordTransferredSinceReset;

        /// <summary>Suspends reading while a reset is in progress, so nothing stale is re-read.</summary>
        private volatile bool _suspendRecognition;

        /// <summary>
        /// True between asking Google Translate to empty its source box and actually seeing it
        /// empty. Until then the record of which words have already been typed is kept, because the
        /// box may well still be showing them.
        /// </summary>
        private bool _awaitingEmptyPage;

        /// <summary>When the current uninterrupted run of recognition began.</summary>
        private DateTime _runStartedAt = DateTime.Now;

        private string _lastSentText = string.Empty;

        /// <summary>
        /// The last character Cloudict typed into another application, and the window it went to.
        /// Unlike <see cref="_lastSentText"/>, which describes only the current phrase and is wiped
        /// at every pause, this survives pauses and restarts — it is what tells the first word after
        /// a pause that it is continuing something. Null when the last thing sent left the content
        /// unknowable (a Backspace, a Delete).
        /// </summary>
        private char? _lastTypedChar;
        private long _lastTypedWindow;

        private VoiceCommandProcessor _commands;

        /// <summary>
        /// Serialises everything that decides what goes out and then sends it: taking the next word,
        /// running a command, typing. The paced loop, a reset's flush and the "transfer everything
        /// now" button all send words, and without one gate around the whole of "take a word, act on
        /// it" two of them could take neighbouring words and send them in the wrong order. Always
        /// acquired before <see cref="_gate"/>, never while holding it.
        /// </summary>
        private readonly object _typeGate = new object();

        /// <summary>
        /// Words taken from the page but not yet acted on because they are the beginning of a longer
        /// voice command ("علامت" may be about to become "علامت سوال"). Guarded by <see cref="_typeGate"/>.
        /// </summary>
        private readonly List<string> _held = new List<string>();
        private int _heldCount;

        public DictationSession(
            ISpeechEngine engine,
            ITextInjector injector,
            Func<AppSettings> settingsAccessor,
            IDictationOutput output)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _injector = injector ?? throw new ArgumentNullException(nameof(injector));
            _settings = settingsAccessor ?? throw new ArgumentNullException(nameof(settingsAccessor));
            _output = output ?? throw new ArgumentNullException(nameof(output));
        }

        /// <summary>Status updates, as localization keys.</summary>
        public event EventHandler<EngineStatusEventArgs> StatusChanged;

        /// <summary>The raw text currently shown by Google Translate.</summary>
        public event EventHandler<string> RecognizedTextChanged;

        /// <summary>A voice command matched and ran; carries the command's phrase.</summary>
        public event EventHandler<string> CommandExecuted;

        /// <summary>
        /// Raised when the page stops and automatic restart is disabled, or recovery fails.
        /// The session cannot tear itself down from inside its own loops, so the owner is asked
        /// to call <see cref="StopAsync"/>.
        /// </summary>
        public event EventHandler AutoStopped;

        /// <summary>
        /// Raised once when the machine is found to have been asleep while the session was running.
        /// By then the session has already stopped reading and typing; the owner is asked to stop it
        /// and restart whatever lost its connection during the sleep. See <see cref="SuspendDetector"/>.
        /// </summary>
        public event EventHandler SystemResumed;

        private int _resumeReported;

        /// <summary>The wall clock the sleep check reads. Replaceable so a test can make an hour pass.</summary>
        internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        /// <summary>
        /// A cap on how long recognition may run without a reset, in milliseconds. Zero — the
        /// default — leaves the behaviour exactly as it was.
        ///
        /// <para>This exists for audio that never pauses. Every reset until now was triggered by the
        /// recognised text going still, which is what happens when a person stops to breathe: the
        /// pause flushes what is pending, empties Google Translate's box and starts again, so the
        /// page never has to hold a long phrase. A recording played straight through never goes
        /// still, so that never fired, and Google was left revising one ever-growing phrase until it
        /// started rewriting earlier words wholesale. A person dictating with normal pauses will
        /// never reach this cap; a voice note will.</para>
        /// </summary>
        public int MaxContinuousMs { get; set; }

        /// <summary>
        /// Optional: reports whether the audio being listened to is currently silent.
        ///
        /// <para>Given one, the cap can be honoured at a gap in the audio rather than in the middle
        /// of a word. A reset costs a second or so during which nothing is heard — harmless in a
        /// pause, and the loss of a word or two if it lands mid-sentence.</para>
        /// </summary>
        public Func<bool> SourceIsQuiet { get; set; }

        /// <summary>
        /// Optional: reads what precedes the caret in the application being typed into, so the first
        /// word of each phrase knows whether it needs a space in front. Without one — or where the
        /// application cannot be asked — the decision falls back on what Cloudict typed there itself.
        /// </summary>
        public ICaretContext CaretContext { get; set; }

        /// <summary>True while dictation is running.</summary>
        public bool IsRunning { get; private set; }

        /// <summary>True when a page stop was accepted because keep-alive was disabled.</summary>
        public bool StoppedForDisabledKeepAlive { get; private set; }

        /// <summary>
        /// The localization key that explains the last <see cref="AutoStopped"/>, when it is more
        /// specific than "the microphone was lost". Null otherwise.
        /// </summary>
        public string AutoStopReasonKey { get; private set; }

        /// <summary>
        /// True while the microphone is being restarted. The microphone genuinely is off during this
        /// second or so, which the status badge would otherwise report as the user having lost it.
        /// </summary>
        public bool IsResetting => _suspendRecognition;

        /// <summary>
        /// When true, words are typed straight into the focused application. When false they
        /// accumulate in the final-text box for the user to review and copy.
        /// </summary>
        public bool IsLiveTransfer { get; set; }

        /// <summary>Replaces the active voice-command set, e.g. after the user edits it in Settings.</summary>
        public void UpdateCommands(VoiceCommandProcessor processor)
        {
            lock (_gate) _commands = processor;
        }

        private void Report(string key, params object[] args) =>
            StatusChanged?.Invoke(this, new EngineStatusEventArgs(key, args));

        #region Start / stop

        /// <summary>Starts listening and begins transferring recognized words.</summary>
        public async Task<bool> StartAsync()
        {
            if (IsRunning) return true;

            if (!await _engine.OpenBrowserAsync()) return false;

            // Whatever is on the page belongs to the session before this one — most often because
            // Google Translate switched its own microphone off mid-dictation and left the phrase
            // sitting there. Starting on top of it read it as brand-new speech on the first poll and
            // typed the whole thing again: the rare "it suddenly sent text I had already had".
            var leftover = await _engine.ClearSourceTextAsync();

            if (!await _engine.StartListeningAsync()) return false;

            // A fresh start after a wake: the guard that froze the previous session is lifted.
            _suspendRecognition = false;
            _microphoneFailed = false;
            StoppedForDisabledKeepAlive = false;
            AutoStopReasonKey = null;
            _microphoneMisses = 0;
            _faultRecoveries = 0;
            _lastHealthCheck = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _resumeReported, 0);

            ResetRecognitionState();
            DropHeldWords();

            // If it would not clear, the text is still there to be read. Record it as already
            // handled rather than hoping it goes away.
            if (!string.IsNullOrWhiteSpace(leftover)) MarkAlreadyHandled(leftover);

            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;

            IsRunning = true;
            WarmUpCaretContext();
            _pollLoop = Task.Run(() => PollLoopAsync(token), token);
            _transferLoop = Task.Run(() => TransferLoopAsync(token), token);

            Report("Main_St_StartingRecognition");
            return true;
        }

        /// <summary>
        /// Stops listening. Buffered text is left alone: when the user is dictating into Cloudict's
        /// own box rather than another application, clearing it on Stop would throw away exactly
        /// what they were collecting.
        /// </summary>
        public async Task StopAsync()
        {
            if (!IsRunning) return;

            IsRunning = false;

            // What Cloudict typed last only describes the field while Cloudict is the one typing.
            // A stop is precisely when people edit by hand — add the space themselves, delete a
            // word, click elsewhere — so after it, only the field itself is trusted. Keeping this
            // across a stop is what put a second space after one the user had typed.
            lock (_gate) _lastTypedChar = null;

            try { _cancellation?.Cancel(); }
            catch (Exception ex) { Debug.WriteLine($"[DictationSession] cancel: {ex.Message}"); }

            // The loops are let finish before the microphone is switched off. A pause-reset
            // in flight switches it off and back on again; stopping first meant the reset's "on"
            // could come after the user's "off", and dictation carried on after stop. Waiting here,
            // and the engine serialising microphone operations, means the stop always comes last.
            try
            {
                if (_pollLoop != null) await _pollLoop.WaitAsync(TimeSpan.FromSeconds(8));
                if (_transferLoop != null) await _transferLoop.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) { Debug.WriteLine($"[DictationSession] loop shutdown: {ex.Message}"); }

            await _engine.StopListeningAsync();

            _cancellation?.Dispose();
            _cancellation = null;

            Report("Main_St_MicStopped");
        }

        private void ResetRecognitionState()
        {
            DropHeldWords();

            lock (_gate)
            {
                _allWords.Clear();
                _lastProcessedWordIndex = -1;
                _lastRecognizedText = string.Empty;
                _hasRecognizedText = false;
                _transferStarted = false;
                _initialDelayCompleted = false;
                _wordTransferredSinceReset = false;
                _lastSentText = string.Empty;
                _awaitingEmptyPage = false;
                _runStartedAt = DateTime.Now;
            }
        }

        /// <summary>
        /// Forgets any words held back as the start of a longer voice command, so a phrase begun
        /// before a pause cannot be completed by a word spoken after it.
        /// </summary>
        private void DropHeldWords()
        {
            lock (_typeGate)
            {
                _held.Clear();
                Volatile.Write(ref _heldCount, 0);
            }
        }

        /// <summary>
        /// Takes text that is already on the page as read and typed, so it is never sent again.
        /// Used at the start of a session for anything the previous one left behind.
        /// </summary>
        private void MarkAlreadyHandled(string text)
        {
            lock (_gate)
            {
                _lastRecognizedText = text;

                _allWords.Clear();
                _allWords.AddRange(Whitespace.Split(text.Trim()).Where(w => w.Length > 0));
                _lastProcessedWordIndex = _allWords.Count - 1;

                _hasRecognizedText = true;
                _firstTextDetectedTime = DateTime.Now;
                _lastTextUpdateTime = DateTime.Now;

                // Not "transferred since the last reset" — nothing was sent, so an idle pause must
                // not treat this as a phrase worth flushing and resetting around.
                _wordTransferredSinceReset = false;
                _awaitingEmptyPage = true;
            }
        }

        /// <summary>
        /// Re-arms the inactivity trigger without touching the record of which words have already
        /// been typed.
        ///
        /// <para>This is what a reset does now, and it is the fix for Cloudict's worst bug. The old
        /// code wiped the word bookkeeping the moment it <em>asked</em> Google Translate to empty its
        /// source box. When the box did not actually empty — which is what happens once the page's
        /// own speech recognition has errored, typically after a long idle spell — the leftover text
        /// was read on the very next poll, matched nothing in the wiped list, and went out again. The
        /// next silence repeated the whole cycle, so a finished sentence was retyped over and over
        /// until the user stopped it by hand.</para>
        ///
        /// <para>Keeping the record means leftover text stays recognised as already handled, and the
        /// bookkeeping is cleared later, when the box is actually <em>seen</em> empty.</para>
        /// </summary>
        private void ReArmWithoutForgetting()
        {
            lock (_gate)
            {
                _wordTransferredSinceReset = false;
                _transferStarted = false;
                _initialDelayCompleted = false;
                _lastTextUpdateTime = DateTime.Now;
                _awaitingEmptyPage = true;
                _runStartedAt = DateTime.Now;
            }
        }

        #endregion

        #region Reading loop

        /// <summary>
        /// Samples the page and keeps the word list current, then decides when a silence has gone on
        /// long enough to warrant flushing and restarting the microphone.
        /// </summary>
        private async Task PollLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && Volatile.Read(ref _resumeReported) == 0)
            {
                try
                {
                    if (await SuspendDetector.DelayAsync(TimeSpan.FromMilliseconds(Math.Max(50, Settings.ProcessDelayMs)), token, Clock))
                    {
                        OnSuspendDetected();
                        break;
                    }

                    if (token.IsCancellationRequested) break;
                    if (_suspendRecognition) continue;

                    if (await CheckMicrophoneAsync()) continue;
                    if (token.IsCancellationRequested) break;

                    var text = await _engine.ReadRecognizedTextAsync();

                    if (string.IsNullOrWhiteSpace(text))
                    {
                        // An empty box is the proof that the last reset landed, and the only safe
                        // moment to forget which words have already been typed.
                        if (_awaitingEmptyPage) ResetRecognitionState();
                        else if (_hasRecognizedText) await CheckForInactivityAsync();

                        continue;
                    }

                    if (text == _lastRecognizedText)
                    {
                        if (_hasRecognizedText) await CheckForInactivityAsync();
                        continue;
                    }

                    // Words the page had already shown have vanished from it — Google Translate
                    // occasionally throws away half of what it was showing mid-sentence, usually
                    // just before its recognition stops. Taking the shorter text at face value lost
                    // those words, and worse, left the record of typed words pointing past the end of
                    // the page, so nothing more was typed until dictation was stopped and started by
                    // hand. They are kept and sent instead, and recognition is started afresh so the
                    // page and the record agree again.
                    if (!_awaitingEmptyPage && LostShownWords(text))
                    {
                        DiagnosticLog.Write("DictationSession", "the page dropped words it had already shown; keeping them and restarting recognition");
                        await RecoverFromPageFaultAsync("Main_St_PageDroppedText");
                        continue;
                    }

                    // The box changed while it was still expected to empty. If it is the finished
                    // phrase with more speech added, the word bookkeeping still holds and only the
                    // new tail goes out; if it is an unrelated utterance, the box did empty at some
                    // point between two polls and the slate really is clear.
                    if (_awaitingEmptyPage && !ContinuesFrom(text, _lastRecognizedText))
                        ResetRecognitionState();

                    OnRecognizedText(text);
                    RecognizedTextChanged?.Invoke(this, text);

                    // Text that keeps changing never reaches the inactivity check above, which is
                    // exactly the case this guards.
                    await CheckContinuousRunAsync();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[DictationSession] poll: {ex.Message}");
                }
            }
        }

        private void OnRecognizedText(string text)
        {
            lock (_gate)
            {
                if (!_hasRecognizedText)
                {
                    _firstTextDetectedTime = DateTime.Now;
                    _hasRecognizedText = true;
                }

                _lastTextUpdateTime = DateTime.Now;
                _lastRecognizedText = text;

                // Recognition is working again; any earlier failures are history.
                _faultRecoveries = 0;

                // The page reports the whole phrase each time, revising earlier words as it goes,
                // so the list is rebuilt rather than appended to. Words already transferred are
                // protected by _lastProcessedWordIndex.
                _allWords.Clear();
                _allWords.AddRange(Whitespace.Split(text.Trim()).Where(w => w.Length > 0));

                // A recognizer that punctuates may put a mark on the word before "comma": drop it,
                // or the command would type a second one beside it.
                _commands?.TidyBeforePunctuationCommands(_allWords);
            }
        }

        // The page owns recognition. A Windows capture session can disappear briefly, use a
        // different default device, or belong to another application; none proves this page died.
        private async Task<bool> CheckMicrophoneAsync()
        {
            if (Stopwatch.GetElapsedTime(_lastHealthCheck) < TimeSpan.FromSeconds(1)) return false;
            _lastHealthCheck = Stopwatch.GetTimestamp();
            var listening = await _engine.IsMicrophoneOnAsync();
            if (!IsRunning) return true;
            if (listening != false)
            {
                _microphoneMisses = 0;
                return false;
            }

            // Off. Why, before anything else: a session that broke while the user was dictating —
            // a network error, one that died as it started, one cut off mid-sentence — is recovered
            // straight away, and whatever the keep-listening switch says. That switch is about
            // Google stopping because nobody spoke; treating a failure as that case is what used to
            // end dictation in the middle of a sentence.
            var why = await _engine.ClassifyPageStopAsync();
            if (!IsRunning) return true;
            if (why == PageStopKind.Fault)
            {
                _microphoneMisses = 0;
                await RecoverFromPageFaultAsync("Main_St_RecoveringRecognition");
                return true;
            }

            if (++_microphoneMisses < 3) return false;
            if (!Settings.KeepMicrophoneActive)
            {
                // Preserve the final tail without clearing the page or turning capture back on.
                _suspendRecognition = true;
                try
                {
                    var finalText = await _engine.ReadRecognizedTextAsync();
                    if (!IsRunning) return true;
                    if (!string.IsNullOrWhiteSpace(finalText) && finalText != _lastRecognizedText && !LostShownWords(finalText))
                    {
                        OnRecognizedText(finalText);
                        RecognizedTextChanged?.Invoke(this, finalText);
                    }
                    await FlushPendingWordsAsync();
                    if (!IsRunning) return true;
                    RequestMicrophoneStop();
                    return true;
                }
                finally
                {
                    if (!_microphoneFailed && Volatile.Read(ref _resumeReported) == 0) _suspendRecognition = false;
                }
            }
            DiagnosticLog.Write("DictationSession", "page microphone off for three checks; preserving pending words and recovering");
            Report("Main_St_RecoveringMic");
            await PerformResetAsync(keepAliveRecovery: true);
            return true;
        }

        /// <summary>
        /// Recovers from recognition that broke while the user was dictating: what is pending goes
        /// out, the page is cleared and its microphone restarted — exactly the stop-and-start the user
        /// otherwise had to do by hand. The engine decides on the way whether the page or the whole
        /// browser needs replacing first. Gives up, keeping every word, if it keeps failing.
        /// </summary>
        private async Task RecoverFromPageFaultAsync(string statusKey)
        {
            if (!IsRunning) return;

            if (++_faultRecoveries > MaxFaultRecoveries)
            {
                DiagnosticLog.Write("DictationSession", "recognition kept failing; keeping pending words and requesting stop");
                _suspendRecognition = true;
                _microphoneFailed = true;
                await FlushPendingWordsAsync();
                if (!IsRunning) return;

                AutoStopReasonKey = _engine.RecognitionUnreachableKey;
                Report(AutoStopReasonKey);
                AutoStopped?.Invoke(this, EventArgs.Empty);
                return;
            }

            DiagnosticLog.Write("DictationSession", $"recognition broke ({statusKey}); recovery {_faultRecoveries} of {MaxFaultRecoveries}");
            Report(statusKey);
            await PerformResetAsync();
        }

        /// <summary>
        /// True when <paramref name="text"/> is missing a good part of what the page was showing
        /// a moment ago. See <see cref="LostShownWords(IReadOnlyList{string}, IReadOnlyList{string})"/>.
        /// </summary>
        private bool LostShownWords(string text)
        {
            var now = Whitespace.Split(text.Trim()).Where(w => w.Length > 0).ToList();
            lock (_gate) return LostShownWords(_allWords, now);
        }

        /// <summary>
        /// Google revises what it shows all the time, and a revision can make the text a word or two
        /// shorter ("I would" becoming "I'd"). Losing four words or more and nearly a third of the
        /// text at once is not a revision: it is the page discarding what it had.
        /// </summary>
        internal static bool LostShownWords(IReadOnlyList<string> shown, IReadOnlyList<string> now)
        {
            if (shown == null || now == null || shown.Count < 5) return false;
            var lost = shown.Count - now.Count;
            return lost >= 4 && now.Count * 10 <= shown.Count * 7;
        }

        private void RequestMicrophoneStop()
        {
            StoppedForDisabledKeepAlive = true;
            _microphoneFailed = true;
            Report("Main_St_MicStoppedManualMode");
            AutoStopped?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// True when <paramref name="text"/> is <paramref name="previous"/> with nothing removed —
        /// either exactly it, or it followed by more words.
        ///
        /// <para>This is how a phrase Google Translate hands back after being told to forget it is
        /// told apart from a genuinely new utterance. It is a comparison of what is on the page
        /// rather than a guess about timing, so a user who really does repeat themselves is not
        /// silently ignored: by then the box will have been seen empty and the slate wiped.</para>
        /// </summary>
        internal static bool ContinuesFrom(string text, string previous)
        {
            if (string.IsNullOrWhiteSpace(previous) || string.IsNullOrWhiteSpace(text)) return false;

            var a = text.Trim();
            var b = previous.Trim();

            if (string.Equals(a, b, StringComparison.Ordinal)) return true;

            // The boundary check matters: "سلامت" starts with "سلام" but is a different word, and
            // skipping it would swallow speech the user never got back.
            return a.Length > b.Length
                   && a.StartsWith(b, StringComparison.Ordinal)
                   && char.IsWhiteSpace(a[b.Length]);
        }

        /// <summary>
        /// After a silence, sends anything still pending and restarts the microphone so Google's
        /// buffer stays short. Only fires when a word actually went out since the last reset.
        /// </summary>
        private async Task CheckForInactivityAsync()
        {
            bool shouldReset;

            lock (_gate)
            {
                shouldReset = _hasRecognizedText
                              && _wordTransferredSinceReset
                              && (DateTime.Now - _lastTextUpdateTime).TotalMilliseconds >= Settings.InactivityDelayMs;
            }

            if (!shouldReset) return;

            await PerformResetAsync();
        }

        /// <summary>
        /// Honours <see cref="MaxContinuousMs"/> for audio that never goes quiet long enough to
        /// reach the inactivity check.
        ///
        /// <para>Where the source's level is known, a gap in the audio is preferred: the cap is met
        /// early if the audio happens to be silent, so the reset lands between sentences instead of
        /// through the middle of one. Google Translate's own recognition takes the same view of a
        /// pause, which is why dictating by voice has always worked well.</para>
        /// </summary>
        private async Task CheckContinuousRunAsync()
        {
            if (MaxContinuousMs <= 0) return;

            bool due;

            lock (_gate)
            {
                if (!_hasRecognizedText || !_wordTransferredSinceReset) return;

                var running = (DateTime.Now - _runStartedAt).TotalMilliseconds;
                var quiet = SafeIsQuiet();

                due = running >= MaxContinuousMs || (quiet && running >= MaxContinuousMs / 3.0);
            }

            if (!due) return;

            Report("Main_St_LongRunReset");
            await PerformResetAsync();
        }

        /// <summary>
        /// The machine slept while dictation was running. Both loops stop on the spot — before
        /// reading the page or typing a word — and the owner is told once. Neither the page nor the
        /// word record can be trusted any more, so nothing is salvaged from them.
        /// </summary>
        private void OnSuspendDetected()
        {
            _suspendRecognition = true;

            if (Interlocked.Exchange(ref _resumeReported, 1) == 0)
                SystemResumed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>A misbehaving level probe must not be able to stop dictation.</summary>
        private bool SafeIsQuiet()
        {
            try { return SourceIsQuiet?.Invoke() == true; }
            catch (Exception ex) { Debug.WriteLine($"[DictationSession] quiet probe: {ex.Message}"); return false; }
        }

        /// <summary>
        /// Flushes what is pending, empties Google Translate's box and restarts its microphone.
        /// Shared by both things that ask for it: a silence, and a run that has gone on too long.
        /// The keep-alive flag applies only when recovering a microphone stopped by the page.
        /// </summary>
        private async Task PerformResetAsync(bool keepAliveRecovery = false)
        {
            // Stop observing *before* the reset: reading or transferring while the box is being
            // cleared is what used to re-send text that had already been typed.
            if (!IsRunning) return;
            _suspendRecognition = true;

            try
            {
                Report("Main_St_QuickTransferReset");

                // Let the word-by-word loop finish whatever it is mid-way through before the
                // remainder goes out in one piece, so the two cannot interleave. If the machine
                // slept in the meantime, what is pending belongs to before the sleep: drop it.
                if (await SuspendDetector.DelayAsync(TimeSpan.FromMilliseconds(400), CancellationToken.None, Clock))
                {
                    OnSuspendDetected();
                    return;
                }

                // Stopped while this reset was getting going: type nothing more, and do not switch
                // the microphone back on — both would happen after the user said stop.
                if (!IsRunning) return;

                // Recognition can finalize its last words when the page switches itself off.
                // Sample that tail before clearing, using the existing word index to avoid repeats.
                var finalText = await _engine.ReadRecognizedTextAsync();
                if (!IsRunning) return;
                if (!string.IsNullOrWhiteSpace(finalText) && finalText != _lastRecognizedText && !LostShownWords(finalText))
                    OnRecognizedText(finalText);

                await FlushPendingWordsAsync();

                if (!IsRunning) return;

                // Keep-alive is optional; normal dictation resets and their retries are not.
                if (keepAliveRecovery && !Settings.KeepMicrophoneActive)
                {
                    RequestMicrophoneStop();
                    return;
                }
                var reset = await _engine.ResetMicrophoneAsync();

                // An engine reset already in flight cannot be cancelled; release capture if the
                // user disabled continuous listening while it was awaiting the browser.
                if (IsRunning && keepAliveRecovery && !Settings.KeepMicrophoneActive)
                {
                    await _engine.StopListeningAsync();
                    if (IsRunning) RequestMicrophoneStop();
                    return;
                }

                // A transient speech-service error must not be treated as a manual Stop. Retrying
                // start alone preserves the reset's clear result and never clears untransferred text.
                var listening = reset.Listening;
                for (var attempt = 0; !listening && attempt < 2 && IsRunning && (!keepAliveRecovery || Settings.KeepMicrophoneActive); attempt++)
                {
                    await Task.Delay(500);
                    if (!IsRunning) return;
                    if (keepAliveRecovery && !Settings.KeepMicrophoneActive) break;
                    listening = await _engine.StartListeningAsync();
                }
                if (!IsRunning) return;
                if (keepAliveRecovery && !Settings.KeepMicrophoneActive)
                {
                    await _engine.StopListeningAsync();
                    if (IsRunning) RequestMicrophoneStop();
                    return;
                }
                _microphoneMisses = 0;
                _lastHealthCheck = Stopwatch.GetTimestamp();

                // Nothing held before the pause may be completed by a word spoken after it.
                DropHeldWords();

                // Whether or not the page claims to have emptied its box, what has already been
                // typed stays on the record until an empty box is actually observed.
                ReArmWithoutForgetting();

                if (!listening)
                {
                    // Nothing more will ever be heard, so sitting here pretending to listen only
                    // invites the page to hand back the same text again.
                    AutoStopReasonKey = _engine.MicrophoneLostKey;
                    Report(AutoStopReasonKey ?? "Main_St_MicLost");
                    _microphoneFailed = true;
                    DiagnosticLog.Write("DictationSession", "microphone recovery exhausted; requesting stop");
                    AutoStopped?.Invoke(this, EventArgs.Empty);
                    return;
                }

                Report(reset.SourceCleared ? "Main_St_MicReset" : "Main_St_ResetIncomplete");
            }
            catch (Exception ex)
            {
                Report("Main_St_MicResetErrorPrefix_Fmt", ex.Message);
            }
            finally
            {
                // Lifted when the reset is over — unless the machine slept, in which case the
                // session stays frozen until it is stopped and started again.
                if (Volatile.Read(ref _resumeReported) == 0 && !_microphoneFailed) _suspendRecognition = false;
            }
        }

        /// <summary>
        /// Sends every word not yet transferred, without waiting for the paced loop. Anything held
        /// back as the start of a longer command is settled too: nothing more is coming that could
        /// complete it.
        /// </summary>
        public Task FlushPendingWordsAsync() => Task.Run(() =>
        {
            // Taking the words and sending them happen under one gate, so a word the paced loop is
            // in the middle of cannot be overtaken by the ones after it.
            lock (_typeGate)
            {
                if (!IsRunning) return;
                List<string> pending;

                lock (_gate)
                {
                    int start = _lastProcessedWordIndex + 1;
                    pending = start < _allWords.Count
                        ? _allWords.GetRange(start, _allWords.Count - start)
                        : new List<string>();

                    _lastProcessedWordIndex = _allWords.Count - 1;
                }

                foreach (var word in pending)
                {
                    if (!IsRunning) break;
                    OfferWord(word);
                }

                SettleHeldWords();
            }
        });

        #endregion

        #region Transfer loop

        /// <summary>
        /// Paces words to the target. The initial delay gives Google Translate time to settle on its
        /// first few words before anything is typed, which is what stops half-formed guesses
        /// reaching the user's document.
        /// </summary>
        private async Task TransferLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && Volatile.Read(ref _resumeReported) == 0)
            {
                try
                {
                    if (await SuspendDetector.DelayAsync(TimeSpan.FromMilliseconds(Math.Max(50, Settings.WordByWordDelayMs)), token, Clock))
                    {
                        OnSuspendDetected();
                        break;
                    }

                    if (token.IsCancellationRequested) break;
                    if (_suspendRecognition) continue;

                    // Taking a word and acting on it is one step under _typeGate, so the words go out
                    // in exactly the order they were spoken even if a flush runs at the same time.
                    lock (_typeGate)
                    {
                        string word = null;
                        bool settleHeld = false;

                        lock (_gate)
                        {
                            if (!_hasRecognizedText) continue;

                            if (!_transferStarted)
                            {
                                if (!_initialDelayCompleted)
                                {
                                    var elapsed = DateTime.Now - _firstTextDetectedTime;
                                    if (elapsed.TotalMilliseconds < Settings.TransferStartDelayMs) continue;

                                    _initialDelayCompleted = true;
                                    Report("Main_St_StartTransfer");
                                }

                                _transferStarted = true;
                            }

                            int next = _lastProcessedWordIndex + 1;

                            if (next < _allWords.Count)
                            {
                                word = _allWords[next];
                                _lastProcessedWordIndex = next;
                            }
                            else if (_heldCount > 0
                                     && (DateTime.Now - _lastTextUpdateTime).TotalMilliseconds >= Settings.InactivityDelayMs)
                            {
                                // The speaker stopped on what could have begun a longer command. It
                                // is not going to be completed; it was meant as the word it is.
                                settleHeld = true;
                            }
                            else
                            {
                                continue;
                            }
                        }

                        // A word taken just as stop was pressed is not typed after it.
                        if (token.IsCancellationRequested) break;

                        if (settleHeld) SettleHeldWords();
                        else if (!string.IsNullOrEmpty(word)) OfferWord(word);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Report("Main_St_ProcessErrorPrefix_Fmt", ex.Message);
                }
            }
        }

        /// <summary>
        /// Takes the next spoken word and acts on it: types it, or — when it completes a voice
        /// command — carries the command out at exactly this point in the stream.
        ///
        /// <para>Words arrive here one at a time and strictly in the order they were spoken, and each
        /// is looked at once. A word that might be the first half of a longer command ("علامت" before
        /// "سوال") is held for the next word instead of being typed and erased afterwards, so the words
        /// on either side of a command are never touched and a command is never run a second time as
        /// somebody's "previous word". Caller holds <see cref="_typeGate"/>.</para>
        /// </summary>
        private void OfferWord(string word)
        {
            _held.Add(word);
            Volatile.Write(ref _heldCount, _held.Count);

            SettleHeldWords(final: false);
        }

        /// <summary>
        /// Decides what the held words are. With <paramref name="final"/> false a run that could still
        /// grow into a longer command is left alone; with it true nothing more is coming, so the run is
        /// resolved as it stands. Caller holds <see cref="_typeGate"/> (or the paced loop's gate).
        /// </summary>
        private void SettleHeldWords(bool final = true)
        {
            VoiceCommandProcessor commands;
            lock (_gate) commands = _commands;

            while (IsRunning && _held.Count > 0)
            {
                if (commands != null && commands.HasCommands)
                {
                    if (!final && commands.CouldGrowInto(_held)) break;

                    var match = commands.LongestMatchAt(_held);
                    if (match != null)
                    {
                        // Dropped from the queue before it runs, so a failure cannot make it run again.
                        _held.RemoveRange(0, match.WordCount);
                        Volatile.Write(ref _heldCount, _held.Count);

                        RunCommand(commands, match.Command);
                        continue;
                    }
                }

                var plain = _held[0];
                _held.RemoveAt(0);
                Volatile.Write(ref _heldCount, _held.Count);

                Emit(plain);
                lock (_gate) _wordTransferredSinceReset = true;
            }

            Volatile.Write(ref _heldCount, _held.Count);
        }

        private void RunCommand(VoiceCommandProcessor commands, VoiceCommand command)
        {
            if (!IsRunning) return;
            try
            {
                var text = commands.Execute(command);

                CommandExecuted?.Invoke(this, command.Phrase);

                if (command.ActionType == CommandActionType.TypeText)
                {
                    // Treated as a word of its own: one space from whatever precedes it, and the
                    // next word will be separated from it in turn.
                    if (!string.IsNullOrEmpty(text)) Emit(text);
                }
                else if (command.ActionType == CommandActionType.SendKeys)
                {
                    RememberCommandKey(command.ActionValue);
                }

                lock (_gate) _wordTransferredSinceReset = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DictationSession] command '{command?.Phrase}': {ex.Message}");
            }
        }

        /// <summary>
        /// Sends one piece of text to wherever output is going.
        ///
        /// <para>The leading-space decision is made <em>here, at send time</em>, reading the
        /// up-to-date destination. Deciding it when the word was queued raced with the previous
        /// word's delayed send and produced the classic "first two words stick together" bug.</para>
        /// </summary>
        private void Emit(string text, bool prefixSpace = true)
        {
            if (!IsRunning || string.IsNullOrEmpty(text)) return;

            // Chinese, Japanese and Khmer come from the offline recognizer a character or syllable
            // at a time, written without spaces between them.
            if (text[0] == Offline.LiveTranscript.JoinMarker)
            {
                text = text.Substring(1);
                prefixSpace = false;
                if (text.Length == 0) return;
            }

            if (IsLiveTransfer)
            {
                var toSend = text;

                if (prefixSpace)
                {
                    // Within a phrase the answer is in what this phrase has already sent. For the
                    // first word of a phrase — at the start, and after every pause — it has to come
                    // from the destination itself, or from what was typed there last.
                    var needsSpace = string.IsNullOrEmpty(_lastSentText)
                        ? NeedsSeparatorBeforePhrase()
                        : !char.IsWhiteSpace(_lastSentText[^1]);

                    if (needsSpace) toSend = " " + toSend;
                }

                try
                {
                    // The caret probe above can wait for a slow target. A Stop arriving during
                    // that wait must still prevent this word from reaching the application.
                    if (!IsRunning) return;
                    _injector.TypeText(toSend);
                    _lastSentText += toSend;
                    RememberTyped(toSend[^1]);
                }
                catch (Exception ex)
                {
                    Report("Main_St_SendErrorPrefix_Fmt", ex.Message);
                }

                return;
            }

            // Buffered: insert at the caret so the user can direct where words land.
            var current = _output.FinalText ?? string.Empty;
            var caret = Math.Clamp(_output.CaretIndex, 0, current.Length);

            var insert = text;
            if (prefixSpace && caret > 0 && current[caret - 1] != ' ')
                insert = " " + insert;

            _output.FinalText = current.Substring(0, caret) + insert + current.Substring(caret);
            _output.CaretIndex = caret + insert.Length;
            _output.FocusFinalText();
        }

        /// <summary>
        /// Decides whether the first word of a phrase needs a space in front of it.
        ///
        /// <para>Every phrase used to start bare, because the only record consulted was the current
        /// phrase's, and a pause wipes that. So the first word after each pause ran straight into
        /// the last word before it, and the first word of a session ran into whatever was already in
        /// the field. The destination is now asked directly what precedes the caret, which also
        /// copes with the user having typed or moved the caret in between. Where it cannot be asked,
        /// what Cloudict itself typed last is used — but only if input is still going to the same
        /// window, so a phrase dictated into a fresh, empty field is not given a stray space.</para>
        /// </summary>
        internal bool NeedsSeparatorBeforePhrase()
        {
            var caret = CaretContext;

            if (caret != null)
            {
                var probe = ProbeWithRetries(caret);
                if (probe.IsKnown) return NeedsSpaceAfter(probe.CharBefore);
            }

            char? last;
            long lastWindow;
            lock (_gate) { last = _lastTypedChar; lastWindow = _lastTypedWindow; }

            if (last == null) return false;

            var window = SafeWindowId();
            if (window != 0 && lastWindow != 0 && window != lastWindow) return false;

            return NeedsSpaceAfter(last);
        }

        /// <summary>
        /// Asks the destination once, in the background, as dictation starts — and ignores the answer.
        ///
        /// <para>Chrome, Edge and other Chromium applications build their accessibility tree only
        /// once something asks for it, so the very first question gets "unknown" and only later ones
        /// a real answer. Measured: first probe unknown, every probe after it correct. Asking here,
        /// seconds before the first word is ready, means the first phrase gets a real answer too.</para>
        /// </summary>
        private void WarmUpCaretContext()
        {
            var caret = CaretContext;
            if (caret == null || !IsLiveTransfer) return;

            _ = Task.Run(() =>
            {
                try { caret.ProbeCharBeforeCaret(); }
                catch (Exception ex) { Debug.WriteLine($"[DictationSession] caret warm-up: {ex.Message}"); }
            });
        }

        /// <summary>
        /// Pauses between attempts to read the caret when the field answers "unknown".
        ///
        /// <para>One attempt was not enough. Chrome, Edge and Electron applications build their
        /// accessibility tree only when asked, and answer the very first question "unknown" while
        /// they do — measured: unknown at once, correct 0.4 s later. Asking only once meant the first
        /// phrase after a start fell back on memory, and memory cannot know about a space the user
        /// typed by hand. An application that genuinely cannot answer says so in ~20 ms each time,
        /// so the retries cost it well under a second, once per phrase, against a start delay of two.</para>
        /// </summary>
        internal static readonly int[] ProbeRetryDelaysMs = { 200, 400 };

        private static CaretProbe ProbeWithRetries(ICaretContext caret)
        {
            for (int attempt = 0; ; attempt++)
            {
                CaretProbe probe;
                try { probe = caret.ProbeCharBeforeCaret(); }
                catch (Exception ex) { Debug.WriteLine($"[DictationSession] caret probe: {ex.Message}"); probe = CaretProbe.Unknown; }

                if (probe.IsKnown || attempt >= ProbeRetryDelaysMs.Length) return probe;

                Thread.Sleep(ProbeRetryDelaysMs[attempt]);
            }
        }

        /// <summary>
        /// A space is needed after anything but whitespace and an opening bracket or quote — and
        /// never at the very start of a field.
        /// </summary>
        internal static bool NeedsSpaceAfter(char? before) =>
            before is char c && !char.IsWhiteSpace(c) && OpeningMarks.IndexOf(c) < 0
            && !CaretProbe.IsLayoutMarker(c);

        private const string OpeningMarks = "([{«‹“‘„";

        private void RememberTyped(char last)
        {
            var window = SafeWindowId();
            lock (_gate)
            {
                _lastTypedChar = last;
                _lastTypedWindow = window;
            }
        }

        /// <summary>
        /// Keeps the spacing memory true after a key command. Enter, Tab and Space leave whitespace
        /// before the caret — the word after an Enter command must not start its new line with a
        /// space. Backspace takes back the last character typed. Delete works on the other side of
        /// the caret and changes nothing before it. Anything else (a word-delete, an arrow) leaves
        /// something unknown there, which the destination is asked about instead.
        /// </summary>
        private void RememberCommandKey(string key)
        {
            if (!IsLiveTransfer) return;

            var whitespace = WhitespaceForKey(key);
            if (whitespace != null)
            {
                _lastSentText += whitespace;
                RememberTyped(whitespace[^1]);
                return;
            }

            switch ((key ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "delete":
                    return;

                case "backspace" when _lastSentText.Length > 0:
                    _lastSentText = _lastSentText.Substring(0, _lastSentText.Length - 1);
                    if (_lastSentText.Length > 0) RememberTyped(_lastSentText[^1]);
                    else lock (_gate) _lastTypedChar = null;
                    return;

                default:
                    _lastSentText = string.Empty;
                    lock (_gate) _lastTypedChar = null;
                    return;
            }
        }

        internal static string WhitespaceForKey(string key) =>
            (key ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "space" => " ",
                "enter" or "return" => "\n",
                "tab" => "\t",
                _ => null
            };

        private long SafeWindowId()
        {
            try { return CaretContext?.ForegroundWindowId() ?? 0; }
            catch { return 0; }
        }

        #endregion

        private AppSettings Settings => _settings() ?? new AppSettings();

        public void Dispose()
        {
            try { _cancellation?.Cancel(); }
            catch (Exception ex) { Debug.WriteLine($"[DictationSession] dispose: {ex.Message}"); }

            _cancellation?.Dispose();
            _cancellation = null;
        }
    }
}
