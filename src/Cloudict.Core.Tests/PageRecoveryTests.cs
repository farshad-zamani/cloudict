using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cloudict.Abstractions;
using Cloudict.Speech;
using OpenQA.Selenium;
using Xunit;

namespace Cloudict.Core.Tests;

/// <summary>
/// Recognition that breaks while the user is dictating — as opposed to Google stopping because
/// nobody spoke — and a page that throws away words it had already shown.
/// </summary>
public class PageRecoveryTests
{
    #region Classifying a stop (timings measured against the live page)

    private static GoogleTranslateEngine.SpeechWatchState Session(string error = "", long started = 1000,
        long ended = 0, long result = 0, bool speaking = false, long stop = 0, bool running = false) =>
        new() { Error = error, StartedAt = started, EndedAt = ended, ResultAt = result, Speaking = speaking, StopAt = stop, Running = running, Now = ended + 10 };

    [Fact]
    public void Silence_from_the_start_is_idle()
    {
        // Measured: no-speech eight seconds after the start.
        Assert.Equal(PageStopKind.Idle, GoogleTranslateEngine.Classify(Session("no-speech", ended: 9000), out var network));
        Assert.False(network);
    }

    [Fact]
    public void Silence_after_speech_is_idle()
    {
        // Measured: a clean end about fourteen seconds after the last result.
        Assert.Equal(PageStopKind.Idle, GoogleTranslateEngine.Classify(Session(result: 20000, ended: 34000), out _));
    }

    [Fact]
    public void A_network_error_is_a_fault_and_counts_as_a_network_failure()
    {
        Assert.Equal(PageStopKind.Fault, GoogleTranslateEngine.Classify(Session("network", ended: 1300), out var network));
        Assert.True(network);
    }

    [Fact]
    public void A_session_that_dies_as_it_starts_is_a_fault()
    {
        Assert.Equal(PageStopKind.Fault, GoogleTranslateEngine.Classify(Session(ended: 1400), out var network));
        Assert.True(network);
    }

    [Theory]
    [InlineData(true, 0L)]       // still speaking when it ended
    [InlineData(false, 12500L)]  // a result half a second before the end
    public void A_session_cut_off_mid_speech_is_a_fault(bool speaking, long result)
    {
        Assert.Equal(PageStopKind.Fault, GoogleTranslateEngine.Classify(
            Session(speaking: speaking, result: result, ended: 13000), out var network));
        Assert.False(network);
    }

    [Fact]
    public void A_stop_pressed_on_the_page_is_not_a_fault()
    {
        Assert.Equal(PageStopKind.Idle, GoogleTranslateEngine.Classify(
            Session(result: 12500, stop: 12900, ended: 13000), out _));
        Assert.Equal(PageStopKind.Idle, GoogleTranslateEngine.Classify(
            Session("aborted", stop: 5000, ended: 5100), out _));
    }

    [Theory]
    [InlineData("audio-capture")]
    [InlineData("not-allowed")]
    [InlineData("aborted")]
    public void Other_errors_are_faults(string error)
    {
        Assert.Equal(PageStopKind.Fault, GoogleTranslateEngine.Classify(Session(error, ended: 6000), out _));
    }

    [Fact]
    public void Nothing_known_is_unknown()
    {
        Assert.Equal(PageStopKind.Unknown, GoogleTranslateEngine.Classify(null, out _));
        Assert.Equal(PageStopKind.Unknown, GoogleTranslateEngine.Classify(Session(started: 0), out _));
        Assert.Equal(PageStopKind.Unknown, GoogleTranslateEngine.Classify(Session(running: true), out _));
    }

    #endregion

    #region Dropped words

    private static List<string> W(string text) => new(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [Theory]
    [InlineData("one two three four five six seven eight", "one two three four", true)]
    [InlineData("one two three four five six seven eight", "five six seven eight nine", false)]   // lost 3
    [InlineData("I would like to talk about it", "I'd like to talk about it", false)]           // a revision
    [InlineData("one two three four", "one", false)]                                             // too short to judge
    [InlineData("one two three four five six seven eight nine ten", "six seven eight", true)]
    public void Only_a_real_loss_counts_as_dropped(string shown, string now, bool dropped)
    {
        Assert.Equal(dropped, DictationSession.LostShownWords(W(shown), W(now)));
    }

    #endregion

    #region Lost browser

    [Fact]
    public void A_gone_browser_is_recognised_but_a_failed_script_is_not()
    {
        Assert.True(GoogleTranslateEngine.IsSessionLost(new NoSuchWindowException("no such window")));
        Assert.True(GoogleTranslateEngine.IsSessionLost(new WebDriverException("invalid session id")));
        Assert.True(GoogleTranslateEngine.IsSessionLost(new WebDriverException("x", new System.Net.Http.HttpRequestException("refused"))));
        Assert.False(GoogleTranslateEngine.IsSessionLost(new WebDriverException("javascript error: b is null")));
        Assert.False(GoogleTranslateEngine.IsSessionLost(new WebDriverTimeoutException("timeout")));
        Assert.False(GoogleTranslateEngine.IsSessionLost(new InvalidOperationException()));
    }

    #endregion

    #region Session behaviour

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_fault_is_recovered_at_once_in_both_keep_alive_modes_and_keeps_the_words(bool keepAlive)
    {
        var settings = Settings(keepAlive);
        var engine = new Engine();
        var output = new Output();
        using var session = new DictationSession(engine, new Injector(), () => settings, output);
        var stopped = 0;
        session.AutoStopped += (_, _) => Interlocked.Increment(ref stopped);
        try
        {
            Assert.True(await session.StartAsync());
            engine.Text = "one two three four five six";
            await Until(() => output.FinalText.Length > 0);

            engine.StopKind = PageStopKind.Fault;
            engine.Mic = false;
            await Until(() => engine.Resets == 1 && !session.IsResetting);

            Assert.Equal(0, stopped);
            Assert.True(session.IsRunning);
            Assert.True(engine.Mic);
            Assert.Equal("one two three four five six", output.FinalText);

            engine.StopKind = PageStopKind.Unknown;
            engine.Text = "and more";
            await Until(() => output.FinalText.EndsWith("and more", StringComparison.Ordinal));
            Assert.Equal("one two three four five six and more", output.FinalText);
        }
        finally { await session.StopAsync(); }
    }

    [Fact]
    public async Task A_fault_is_acted_on_at_the_first_off_sample()
    {
        var engine = new Engine { StopKind = PageStopKind.Fault };
        using var session = new DictationSession(engine, new Injector(), () => Settings(false), new Output());
        try
        {
            await session.StartAsync();
            var before = engine.Checks;
            engine.Mic = false;
            await Until(() => engine.Resets == 1);
            Assert.True(engine.Checks - before <= 2, $"recovered after {engine.Checks - before} checks");
        }
        finally { await session.StopAsync(); }
    }

    [Fact]
    public async Task An_idle_stop_with_keep_alive_off_still_stops_as_before()
    {
        var engine = new Engine { StopKind = PageStopKind.Idle };
        using var session = new DictationSession(engine, new Injector(), () => Settings(false), new Output());
        var stopped = 0;
        session.AutoStopped += (_, _) => Interlocked.Increment(ref stopped);
        try
        {
            await session.StartAsync();
            engine.Mic = false;
            await Until(() => Volatile.Read(ref stopped) == 1);
            Assert.Equal(0, engine.Resets);
            Assert.True(session.StoppedForDisabledKeepAlive);
        }
        finally { await session.StopAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Words_the_page_throws_away_are_typed_once_and_recognition_restarts(bool live)
    {
        var settings = Settings(false);
        settings.WordByWordDelayMs = 400;
        var engine = new Engine();
        var output = new Output();
        var injector = new Injector();
        using var session = new DictationSession(engine, injector, () => settings, output) { IsLiveTransfer = live };
        Func<string> typed = () => live ? injector.Text : output.FinalText;
        try
        {
            await session.StartAsync();
            engine.Text = "one two three four five six seven eight";
            await Until(() => typed().Length > 0);

            // The page discards the first half while two words are still to be typed.
            engine.Text = "five six seven";
            await Until(() => engine.Resets == 1 && !session.IsResetting);

            Assert.Equal("one two three four five six seven eight", typed());
            Assert.True(session.IsRunning);

            engine.Text = "nine ten";
            await Until(() => typed().EndsWith("nine ten", StringComparison.Ordinal));
            Assert.Equal("one two three four five six seven eight nine ten", typed());
        }
        finally { await session.StopAsync(); }
    }

    [Fact]
    public async Task Recognition_that_keeps_failing_stops_with_its_own_reason_and_keeps_the_words()
    {
        var settings = Settings(true);
        var engine = new Engine { StopKind = PageStopKind.Fault, DieAfterStart = true };
        var output = new Output();
        using var session = new DictationSession(engine, new Injector(), () => settings, output);
        var stopped = 0;
        session.AutoStopped += (_, _) => Interlocked.Increment(ref stopped);
        try
        {
            await session.StartAsync();
            engine.Text = "one two three four";
            await Until(() => output.FinalText == "one two three four");
            engine.Mic = false;
            await Until(() => Volatile.Read(ref stopped) == 1, seconds: 30);

            Assert.Equal(DictationSession.MaxFaultRecoveries, engine.Resets);
            Assert.Equal("Main_St_RecognitionUnreachable", session.AutoStopReasonKey);
            Assert.Equal("one two three four", output.FinalText);
        }
        finally { await session.StopAsync(); }
    }

    private static AppSettings Settings(bool keepAlive) => new()
    {
        KeepMicrophoneActive = keepAlive, ProcessDelayMs = 50, TransferStartDelayMs = 50,
        WordByWordDelayMs = 50, InactivityDelayMs = 60000
    };

    private static async Task Until(Func<bool> predicate, int seconds = 12)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!predicate() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Assert.True(predicate(), "Timed out waiting for session behavior");
    }

    private sealed class Engine : ISpeechEngine
    {
        public volatile string Text = "";
        public volatile bool Mic = true;
        public volatile PageStopKind StopKind = PageStopKind.Unknown;

        /// <summary>Every restart dies again at once, as on a connection that is down.</summary>
        public bool DieAfterStart;
        public int Starts, Resets, Checks;

        public Task<bool> OpenBrowserAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> StartListeningAsync() { Interlocked.Increment(ref Starts); Mic = true; return Task.FromResult(true); }
        public Task<bool> StopListeningAsync() { Mic = false; return Task.FromResult(true); }
        public Task<bool?> IsMicrophoneOnAsync() { Interlocked.Increment(ref Checks); return Task.FromResult<bool?>(Mic); }
        public Task<PageStopKind> ClassifyPageStopAsync() => Task.FromResult(StopKind);
        public Task<string> ReadRecognizedTextAsync() => Task.FromResult(Text);
        public Task<string> ClearSourceTextAsync() { Text = ""; return Task.FromResult(""); }
        public Task<MicResetResult> ResetMicrophoneAsync()
        {
            Interlocked.Increment(ref Resets);
            Text = "";
            Interlocked.Increment(ref Starts);
            Mic = !DieAfterStart;
            return Task.FromResult(new MicResetResult(true, "", true));
        }
    }

    private sealed class Output : IDictationOutput
    {
        public string FinalText { get; set; } = "";
        public int CaretIndex { get; set; }
        public void FocusFinalText() { }
    }

    private sealed class Injector : ITextInjector
    {
        public volatile string Text = "";
        public bool IsAvailable => true;
        public string UnavailableReasonKey => null;
        public string BackendName => "test";
        public void TypeText(string text) { Text += text; }
        public void SendKey(InjectedKey key) { }
        public void SendChord(InjectedKey key, KeyModifiers modifiers) { }
        public void Refresh() { }
        public void Dispose() { }
    }

    #endregion
}
