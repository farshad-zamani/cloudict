using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cloudict.Abstractions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cloudict.Speech.Offline
{
    /// <summary>
    /// Speech recognition on this computer, with no browser and no connection: the tinyasr engine
    /// Telegram's apps use, running in the <c>cloudict-asr</c> helper.
    ///
    /// <para>To <see cref="DictationSession"/> it looks like the Google Translate page: a text box
    /// that fills as you speak, can be cleared, and a microphone that can be seen to be on. What the
    /// box holds, though, is only words that will not change any more, and clearing it loses no
    /// audio — the recognizer keeps listening throughout. The live, still-changing text is reported
    /// separately by <see cref="LiveTextChanged"/>.</para>
    /// </summary>
    public sealed class OfflineSpeechEngine : ISpeechEngine, IDisposable
    {
        private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(15);

        private readonly OfflineModelStore _store;
        private readonly Func<AppSettings> _settings;
        private readonly Func<IAsrHost> _launch;
        private readonly Func<AppSettings, OfflineModelFile> _modelFor;

        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly object _sync = new();
        private readonly LiveTranscript _transcript = new();

        private IAsrHost _host;
        private string _loadedLanguage;
        private OfflineModelFile _loadedModel;
        private volatile bool _ready;
        private volatile bool _listening;
        private volatile bool _wanted;          // the user wants the microphone on
        private bool _mustShowEmpty;
        private int _taken;                     // released words the session has read
        private string _lastError;
        private string _lastDetail;
        private TaskCompletionSource<bool> _loaded;
        private TaskCompletionSource<bool> _started;
        private TaskCompletionSource<bool> _stopped;

        /// <param name="store">Where the language models are.</param>
        /// <param name="helperPath">The <c>cloudict-asr</c> executable.</param>
        /// <param name="settings">Current settings.</param>
        public OfflineSpeechEngine(OfflineModelStore store, string helperPath, Func<AppSettings> settings)
            : this(store, settings, () => new AsrProcess(helperPath), s => OfflineModels.Active(s)?.File)
        {
        }

        internal OfflineSpeechEngine(OfflineModelStore store, Func<AppSettings> settings, Func<IAsrHost> launch,
            Func<AppSettings, OfflineModelFile> modelFor)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _launch = launch ?? throw new ArgumentNullException(nameof(launch));
            _modelFor = modelFor ?? throw new ArgumentNullException(nameof(modelFor));
        }

        public event EventHandler<EngineStatusEventArgs> StatusChanged;

        /// <summary>The model was loaded or unloaded.</summary>
        public event EventHandler<bool> ReadyChanged;

        /// <summary>The text heard so far, including words that may still change.</summary>
        public event EventHandler<string> LiveTextChanged;

        /// <summary>Puts the helper ahead of other programs while dictating. Optional.</summary>
        public ISpeechPriority Priority { get; set; }

        /// <summary>True once a model is loaded and ready to listen.</summary>
        public bool IsReady => _ready;

        public bool IsListening => _listening;

        public string RecognitionUnreachableKey => "Offline_St_KeepsFailing";

        public string MicrophoneLostKey => "Offline_St_MicLost";

        /// <summary>Starts the helper and loads the model, so that Start is instant.</summary>
        public async Task<bool> OpenBrowserAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try { return await PrepareAsync(ct).ConfigureAwait(false); }
            finally { _gate.Release(); }
        }

        private async Task<bool> PrepareAsync(CancellationToken ct)
        {
            var settings = _settings();
            var language = OfflineModels.BaseLanguage(settings?.TypingLanguage);
            var model = _modelFor(settings);
            if (_ready && _host is { HasExited: false } && _loadedLanguage == language && _loadedModel == model
                && _store.IsInstalled(model))
                return true;

            if (model == null)
            {
                Report("Offline_St_NoModelForLanguage");
                return false;
            }

            if (!_store.IsInstalled(model))
            {
                Shutdown();                 // a deleted model is not used from memory either
                Report("Offline_St_ModelMissing");
                return false;
            }

            Shutdown();
            Report("Offline_St_Loading");

            IAsrHost host;
            try
            {
                host = _launch();
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("OfflineSpeechEngine", $"could not start the engine: {ex}");
                Report("Offline_St_EngineFailed_Fmt", ex.Message);
                return false;
            }

            _host = host;
            _lastError = null;
            var loaded = _loaded = NewSignal();
            host.LineReceived += line => { if (ReferenceEquals(_host, host)) OnLine(line); };
            host.Exited += () => { if (ReferenceEquals(_host, host)) OnExited(); };
            host.Begin();

            if (!Send(new { cmd = "load", model = _store.PathOf(model), vad = _store.PathOf(_store.Vad), lang = language })
                || !await Wait(loaded.Task, LoadTimeout, ct).ConfigureAwait(false))
            {
                var reason = _lastError ?? "no answer";
                Shutdown();
                Report("Offline_St_EngineFailed_Fmt", reason);
                return false;
            }

            _loadedLanguage = language;
            _loadedModel = model;
            SetReady(true);
            Report("Offline_St_Ready");
            return true;
        }

        public async Task<bool> StartListeningAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!await PrepareAsync(CancellationToken.None).ConfigureAwait(false)) return false;

                lock (_sync)
                {
                    _taken = 0;
                    _transcript.Reset();
                    _transcript.KeepPunctuation = _settings()?.AutoPunctuation == true;
                }

                _lastError = _lastDetail = null;
                _wanted = true;
                var started = _started = NewSignal();

                if (!Send(new { cmd = "start" })
                    || !await Wait(started.Task, ReplyTimeout, CancellationToken.None).ConfigureAwait(false))
                {
                    _wanted = false;
                    Report(ErrorKey(_lastError), _lastDetail ?? "no answer");
                    return false;
                }

                ApplyPriority();
                Report("Main_St_MicActivated");
                return true;
            }
            finally { _gate.Release(); }
        }

        public async Task<bool> StopListeningAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                _wanted = false;
                if (!_listening || _host is not { HasExited: false })
                {
                    _listening = false;
                    return true;
                }

                var stopped = _stopped = NewSignal();
                if (Send(new { cmd = "stop" }))
                    await Wait(stopped.Task, ReplyTimeout, CancellationToken.None).ConfigureAwait(false);
                _listening = false;
                Report("Main_St_MicStopped");
                return true;
            }
            finally { _gate.Release(); }
        }

        /// <summary>Makes every word heard so far available to type now, changing or not.</summary>
        public void ReleaseAll()
        {
            lock (_sync) _transcript.ReleaseAll();
        }

        public Task<bool?> IsMicrophoneOnAsync() =>
            Task.FromResult<bool?>(_listening && _host is { HasExited: false });

        // A microphone that stopped while the user wants it on did not stop for silence: the device
        // went away or the engine died. That is recovered at once, whatever the keep-listening switch.
        public Task<PageStopKind> ClassifyPageStopAsync() =>
            Task.FromResult(_wanted && !_listening ? PageStopKind.Fault : PageStopKind.Unknown);

        public Task<string> ReadRecognizedTextAsync()
        {
            lock (_sync)
            {
                if (_mustShowEmpty)
                {
                    // Cleared means seen empty at least once: that is what tells the session its
                    // record of typed words can be forgotten, even if more was said meanwhile.
                    _mustShowEmpty = false;
                    return Task.FromResult(string.Empty);
                }

                _taken = _transcript.ReleasedCount;
                return Task.FromResult(_transcript.Released);
            }
        }

        public Task<string> ClearSourceTextAsync()
        {
            ClearTranscript();
            return Task.FromResult(string.Empty);
        }

        /// <summary>
        /// Empties the text box of what was read from it. The microphone and the recognizer carry on,
        /// and words settled since that reading — said while it was being typed — stay, so nothing
        /// is lost; only a stopped microphone is started again.
        /// </summary>
        public async Task<MicResetResult> ResetMicrophoneAsync()
        {
            ClearTranscript();
            if (_wanted && !_listening)
            {
                await StartListeningAsync().ConfigureAwait(false);
                ClearTranscript();
            }

            return new MicResetResult(true, string.Empty, _listening);
        }

        /// <summary>Stops the helper and frees the model.</summary>
        public async Task CloseAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try { Shutdown(); }
            finally { _gate.Release(); }
        }

        private void ClearTranscript()
        {
            lock (_sync)
            {
                _transcript.Clear(_taken);
                _taken = 0;
                _mustShowEmpty = true;
            }
        }

        private void Shutdown()
        {
            var host = _host;
            _host = null;
            _loadedLanguage = null;
            _wanted = false;
            _listening = false;
            host?.Dispose();
            SetReady(false);
        }

        private bool Send(object command)
        {
            try
            {
                _host?.Send(JsonConvert.SerializeObject(command));
                return _host != null;
            }
            catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or ObjectDisposedException)
            {
                DiagnosticLog.Write("OfflineSpeechEngine", $"the engine stopped listening to commands: {ex.Message}");
                return false;
            }
        }

        private void OnLine(string line)
        {
            JObject message;
            try { message = JObject.Parse(line); }
            catch (JsonException)
            {
                DiagnosticLog.Write("OfflineSpeechEngine", "unreadable line from the engine");
                return;
            }

            switch ((string)message["event"])
            {
                case "loaded":
                    _loaded?.TrySetResult(true);
                    break;

                case "listening":
                    _listening = true;
                    _started?.TrySetResult(true);
                    break;

                case "commit":
                    lock (_sync) _transcript.Commit(Words(message["words"]), (long?)message["ms"] ?? 0);
                    RaiseLiveText();
                    break;

                case "partial":
                    lock (_sync)
                        _transcript.Partial(Words(message["open"]), Words(message["tail"]), (long?)message["ms"] ?? 0);
                    RaiseLiveText();
                    break;

                case "stopped":
                    _listening = false;
                    _stopped?.TrySetResult(true);
                    break;

                case "error":
                    OnError((string)message["code"], (string)message["message"]);
                    break;
            }
        }

        private void OnError(string code, string detail)
        {
            DiagnosticLog.Write("OfflineSpeechEngine", $"{code}: {detail}");
            _lastError = code;
            _lastDetail = detail;

            if (code == "model")
            {
                _lastError = detail;
                _loaded?.TrySetResult(false);
                return;
            }

            if (_started is { Task.IsCompleted: false } started)
            {
                started.TrySetResult(false);
                return; // StartListeningAsync reports it
            }

            if (_listening && code != "protocol") Report(ErrorKey(code), detail);
        }

        private void OnExited()
        {
            DiagnosticLog.Write("OfflineSpeechEngine", "the engine exited");
            var wasWanted = _wanted;
            _listening = false;
            _loadedLanguage = null;
            SetReady(false);
            _loaded?.TrySetResult(false);
            _started?.TrySetResult(false);
            _stopped?.TrySetResult(false);
            if (wasWanted) Report("Offline_St_EngineStopped");
        }

        private static string ErrorKey(string code) => code switch
        {
            "mic-denied" => "Offline_St_MicDenied",
            "no-microphone" => "Offline_St_NoMicrophone",
            "microphone" => "Offline_St_MicError_Fmt",
            _ => "Offline_St_EngineFailed_Fmt"
        };

        private static IReadOnlyList<AsrWord> Words(JToken words) =>
            words is JArray array
                ? array.Select(w => new AsrWord((string)w["t"] ?? string.Empty, (double?)w["s"] ?? 0,
                    (double?)w["e"] ?? 0, (bool?)w["j"] ?? false)).ToList()
                : new List<AsrWord>();

        private void RaiseLiveText()
        {
            string live;
            lock (_sync) live = _transcript.Live;
            LiveTextChanged?.Invoke(this, live);
        }

        private void ApplyPriority()
        {
            if (_settings()?.PrioritizeSpeech == false || _host is not { HasExited: false } host) return;
            try { Priority?.BoostProcessTree(host.ProcessId); }
            catch (Exception ex) { DiagnosticLog.Write("OfflineSpeechEngine", $"priority: {ex.Message}"); }
        }

        private void SetReady(bool ready)
        {
            if (_ready == ready) return;
            _ready = ready;
            ReadyChanged?.Invoke(this, ready);
        }

        private void Report(string key, params object[] args) =>
            StatusChanged?.Invoke(this, new EngineStatusEventArgs(key, args));

        private static TaskCompletionSource<bool> NewSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private static async Task<bool> Wait(Task<bool> signal, TimeSpan timeout, CancellationToken ct)
        {
            try { return await signal.WaitAsync(timeout, ct).ConfigureAwait(false); }
            catch (TimeoutException) { return false; }
        }

        public void Dispose()
        {
            var host = _host;
            _host = null;
            _wanted = false;
            _listening = false;
            host?.Dispose();
        }
    }
}
