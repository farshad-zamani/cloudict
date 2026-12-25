using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cloudict.Abstractions;
using Cloudict.Services;
using Cloudict.Speech;
using Cloudict.Speech.Offline;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cloudict.Core.Tests;

/// <summary>The on-device engine: which words are safe to type, the models on disk, and the
/// helper process behind the session.</summary>
public class OfflineSpeechTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cloudict-offline-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    #region Releasing words

    private static List<AsrWord> Words(params (string Text, double Start, double End)[] words) =>
        words.Select(w => new AsrWord(w.Text, w.Start, w.End)).ToList();

    [Fact]
    public void Committed_words_are_released_at_once()
    {
        var transcript = new LiveTranscript();
        transcript.Commit(Words(("سلام،", 0.2, 0.6), ("خوبی؟", 0.7, 1.1)), 1500);
        Assert.Equal("سلام، خوبی؟", transcript.Released);
    }

    [Fact]
    public void Open_words_wait_until_they_have_stopped_changing()
    {
        var transcript = new LiveTranscript();
        var open = Words(("امروز", 0.2, 0.6), ("هوا", 0.7, 1.0), ("خیلی", 1.1, 1.4));

        transcript.Partial(open, Words(), 4000);
        Assert.Equal("", transcript.Released);                  // seen once

        transcript.Partial(open, Words(), 4300);
        Assert.Equal("", transcript.Released);                  // seen twice

        transcript.Partial(open, Words(("خوب", 3.9, 4.2)), 4600);
        Assert.Equal("امروز هوا", transcript.Released);          // unchanged; two words follow "هوا"
        Assert.Equal("امروز هوا خیلی خوب", transcript.Live);
    }

    [Fact]
    public void A_word_that_is_still_changing_is_not_released()
    {
        var transcript = new LiveTranscript();
        transcript.Partial(Words(("من", 0.1, 0.4), ("دیر", 0.5, 0.8), ("وز", 0.9, 1.1)), Words(), 3000);
        transcript.Partial(Words(("من", 0.1, 0.4), ("دیروز", 0.5, 1.1), ("به", 1.2, 1.4)), Words(), 3400);
        transcript.Partial(Words(("من", 0.1, 0.4), ("دیروز", 0.5, 1.1), ("به", 1.2, 1.4), ("خانه", 1.5, 1.9)), Words(), 3800);

        Assert.Equal("من", transcript.Released);                 // "دیروز" has only been unchanged twice
    }

    // As the recognizer really does it: the same words read again, moved by a few tenths of a
    // second, each only a few hundredths long.
    private static LiveTranscript Released(params (string Text, double Start, double End)[] words)
    {
        var transcript = new LiveTranscript();
        var end = words[^1].End;
        var open = Words(words.Append(("سپس", end + 1, end + 1.04)).Append(("بعد", end + 1.2, end + 1.24)).ToArray());
        for (var i = 0; i < 3; i++) transcript.Partial(open, Words(), (long)((end + 3) * 1000));
        Assert.Equal(words.Length, transcript.Released.Split(' ').Length);
        return transcript;
    }

    [Fact]
    public void Words_that_move_in_time_are_not_typed_twice()
    {
        var transcript = Released(("این", 1.20, 1.24), ("بود", 3.40, 3.44));
        Assert.Equal("این بود", transcript.Released);

        transcript.Commit(Words(("این", 1.32, 1.48), ("بود", 3.64, 3.68), ("که", 3.66, 3.70)), 9000);
        Assert.Equal("این بود که", transcript.Released);
    }

    [Theory]
    [InlineData("این میشود و", "این می و")]     // the released word grew
    [InlineData("این می شود و", "این می شود و")] // or split: the rest is new
    public void A_revision_of_released_words_is_not_typed_again(string reread, string expected)
    {
        var transcript = Released(("این", 0.2, 0.24), ("می", 0.6, 0.64));
        var words = reread.Split(' ').Select((w, i) => (w, 0.2 + i * 0.4, 0.24 + i * 0.4)).ToArray();
        transcript.Commit(Words(words), 2000);
        Assert.Equal(expected, transcript.Released);
    }

    [Fact]
    public void Two_released_words_read_as_one_do_not_swallow_the_next()
    {
        var transcript = Released(("من", 0.2, 0.24), ("می", 0.6, 0.64), ("شود", 0.8, 0.84));
        transcript.Commit(Words(("من", 0.2, 0.24), ("میشود", 0.6, 0.9), ("و", 1.2, 1.24)), 2000);
        Assert.Equal("من می شود و", transcript.Released);
    }

    [Fact]
    public void A_changed_last_word_does_not_replay_an_earlier_look_alike()
    {
        // Seen live: the last released "اشاره" reread as "اشاره‌ای", with an earlier "اشاره" near.
        var transcript = Released(("بدون", 20.5, 20.54), ("اشاره", 20.8, 20.84), ("یا", 21.3, 21.34),
            ("با", 21.48, 21.52), ("اشاره", 21.64, 21.68));
        transcript.Commit(Words(("بدون", 20.48, 20.52), ("اشاره", 20.96, 21.0), ("یا", 21.28, 21.32),
            ("با", 21.44, 21.48), ("اشاره‌ای", 21.6, 21.64), ("کوچک", 22.08, 22.12)), 24000);

        Assert.Equal("بدون اشاره یا با اشاره کوچک", transcript.Released);
    }

    [Fact]
    public void A_commit_behind_the_released_words_adds_nothing()
    {
        var transcript = Released(("یک", 0.2, 0.24), ("دو", 0.6, 0.64), ("سه", 1.0, 1.04));
        transcript.Commit(Words(("یک", 0.2, 0.24), ("دو", 0.6, 0.64)), 2000);
        Assert.Equal("یک دو سه", transcript.Released);
        transcript.Commit(Words(("سه", 1.0, 1.04), ("چهار", 1.4, 1.44)), 3000);
        Assert.Equal("یک دو سه چهار", transcript.Released);
    }

    [Fact]
    public void Repeating_a_word_types_it_again()
    {
        var transcript = new LiveTranscript();
        transcript.Commit(Words(("بله", 0.2, 0.24)), 500);
        transcript.Commit(Words(("بله", 0.5, 0.54), ("بله", 0.8, 0.84)), 1500);
        Assert.Equal("بله بله بله", transcript.Released);
    }

    [Fact]
    public void Sending_everything_takes_the_unsettled_words_once()
    {
        var transcript = new LiveTranscript();
        transcript.Partial(Words(("سلام", 0.1, 0.4)), Words(("دنیا", 0.5, 0.9)), 1000);
        transcript.ReleaseAll();
        transcript.Commit(Words(("سلام", 0.1, 0.4), ("دنیا", 0.5, 0.9)), 1500);
        Assert.Equal("سلام دنیا", transcript.Released);
    }

    [Fact]
    public void A_word_still_being_spoken_is_not_sent_half_made()
    {
        var transcript = new LiveTranscript();
        transcript.Partial(Words(("سلام", 0.1, 0.14)), Words(("دنی", 1.6, 1.64)), 2000);
        transcript.ReleaseAll();
        Assert.Equal("سلام", transcript.Released);

        // Said and settled: the next "send all" takes it, whole.
        transcript.Partial(Words(("سلام", 0.1, 0.14), ("دنیا", 1.6, 1.64)), Words(), 3200);
        transcript.ReleaseAll();
        Assert.Equal("سلام دنیا", transcript.Released);
    }

    [Fact]
    public async Task Words_settled_while_the_last_ones_were_being_typed_survive_the_reset()
    {
        var hosts = new List<Host>();
        using var engine = Engine(hosts, Persian());
        await engine.StartListeningAsync();

        hosts[0].Commit(1000, ("یک", 0.2, 0.24));
        Assert.Equal("یک", await engine.ReadRecognizedTextAsync());
        hosts[0].Commit(2000, ("دو", 1.2, 1.24));                  // spoken while "یک" was being typed

        await engine.ResetMicrophoneAsync();
        Assert.Equal("", await engine.ReadRecognizedTextAsync());
        Assert.Equal("دو", await engine.ReadRecognizedTextAsync());
    }

    [Fact]
    public async Task Speaking_on_while_a_pause_sends_the_text_loses_nothing()
    {
        var hosts = new List<Host>();
        var settings = Persian();
        settings.ProcessDelayMs = 60;
        settings.WordByWordDelayMs = 150;
        settings.TransferStartDelayMs = 60;
        settings.InactivityDelayMs = 300;
        using var engine = Engine(hosts, settings);
        var injector = new Injector();
        using var session = new DictationSession(engine, injector, () => settings, new Output()) { IsLiveTransfer = true };

        Assert.True(await session.StartAsync());
        // "آخر" is typed by the pause's send-everything; the speaker goes on right then.
        var spoke = 0;
        injector.Typing = text =>
        {
            if (text.Trim() == "آخر" && Interlocked.Exchange(ref spoke, 1) == 0)
                hosts[0].Commit(5000, ("بعدی", 4.0, 4.04), ("حرف", 4.3, 4.34));
        };
        hosts[0].Commit(1000, ("اول", 0.2, 0.24), ("دوم", 0.4, 0.44), ("سوم", 0.6, 0.64), ("آخر", 0.8, 0.84));

        await Until(() => injector.Text.Contains("حرف"));
        Assert.Equal("اول دوم سوم آخر بعدی حرف", injector.Text);
        await session.StopAsync();
    }

    [Fact]
    public void Clearing_forgets_only_what_was_released()
    {
        var transcript = new LiveTranscript();
        transcript.Commit(Words(("یک", 0.1, 0.4)), 500);
        transcript.Clear();
        transcript.Commit(Words(("دو", 0.6, 0.9)), 1000);
        Assert.Equal("دو", transcript.Released);
    }

    [Fact]
    public void Punctuation_can_be_turned_off()
    {
        var transcript = new LiveTranscript { KeepPunctuation = false };
        transcript.Commit(Words(("Well,", 0.1, 0.4), ("3.5", 0.5, 0.9), ("...", 1.0, 1.1), ("yes.", 1.2, 1.5)), 2000);
        Assert.Equal("Well 3.5 yes", transcript.Released);
    }

    [Fact]
    public void Words_written_without_spaces_are_marked_for_the_typist_and_shown_joined()
    {
        var transcript = new LiveTranscript();
        transcript.Commit(new[] { new AsrWord("你", 0.1, 0.3), new AsrWord("好", 0.3, 0.5, Join: true) }.ToList(), 1000);
        Assert.Equal("你 ⁣好", transcript.Released);
        Assert.Equal("你好", transcript.Live);
    }

    #endregion

    #region Commands and punctuation

    private static VoiceCommandProcessor Commands(bool ignorePunctuation) => new(new List<VoiceCommand>
    {
        new(1, "اینتر", CommandActionType.SendKeys, "Enter"),
        new(2, "علامت سوال", CommandActionType.TypeText, "؟"),
        new(3, "ویرگول", CommandActionType.TypeText, "،"),
    }, ignorePunctuation: ignorePunctuation);

    [Theory]
    [InlineData("اینتر.", 1)]
    [InlineData("«اینتر»،", 0)]                    // quotes are not the recognizer's sentence marks
    [InlineData("علامت, سوال؟", 2)]
    public void A_punctuating_recognizer_still_gives_commands(string heard, int words)
    {
        var match = Commands(ignorePunctuation: true).LongestMatchAt(heard.Split(' '));
        Assert.Equal(words, match?.WordCount ?? 0);
    }

    [Fact]
    public void Punctuation_is_compared_as_before_for_the_browser_engine()
    {
        Assert.Null(Commands(ignorePunctuation: false).LongestMatchAt(new[] { "اینتر." }));
    }

    [Fact]
    public void A_mark_before_a_punctuation_command_is_dropped()
    {
        var words = new List<string> { "سلام،", "ویرگول.", "خوبی.", "علامت", "سوال." };
        Commands(ignorePunctuation: true).TidyBeforePunctuationCommands(words);
        Assert.Equal(new[] { "سلام", "ویرگول.", "خوبی", "علامت", "سوال." }, words);
    }

    #endregion

    #region Models on disk

    private static byte[] Gzip(string content)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(content));
        return buffer.ToArray();
    }

    private static OfflineModelFile Describe(string name, byte[] download) =>
        new(name, download.Length, Convert.ToHexString(SHA256.HashData(download)).ToLowerInvariant());

    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = new();
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            var name = request.RequestUri!.Segments[^1];
            return Task.FromResult(Files.TryGetValue(name, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private (OfflineModelStore Store, Server Server, OfflineModelFile Model) Store()
    {
        var model = Gzip("persian model");
        var vad = Gzip("voice activity");
        var server = new Server { Files = { ["fa.tzf.gz"] = model, ["vad.onnx.gz"] = vad } };
        var file = Describe("fa.tzf", model);
        var voice = Describe("vad.onnx", vad);
        var store = new OfflineModelStore(_folder, server, voice);
        return (store, server, file);
    }

    [Fact]
    public async Task A_download_is_verified_unpacked_and_reported()
    {
        var (store, _, file) = Store();
        Assert.False(store.IsInstalled(file));
        Assert.True(store.BytesToDownload(file) > 0);

        var last = 0.0;
        await store.DownloadAsync(file, new Progress(p => last = p));

        Assert.True(store.IsInstalled(file));
        Assert.Equal("persian model", File.ReadAllText(store.PathOf(file)));
        Assert.Equal(1.0, last);
        Assert.Equal(0, store.BytesToDownload(file));
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Fact]
    public async Task An_altered_download_is_refused_and_leaves_nothing()
    {
        var (store, server, file) = Store();
        var tampered = server.Files["fa.tzf.gz"].ToArray();
        tampered[^10] ^= 0xFF;
        server.Files["fa.tzf.gz"] = tampered;

        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync(file));

        Assert.False(store.IsInstalled(file));
        Assert.DoesNotContain(Directory.GetFiles(_folder), f => f.EndsWith(".part") || f.EndsWith("fa.tzf"));
    }

    [Fact]
    public async Task Deleting_the_last_model_removes_the_voice_activity_model_too()
    {
        var (store, _, file) = Store();
        await store.DownloadAsync(file);
        store.Delete(file);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task A_model_published_uncompressed_is_kept_as_it_comes()
    {
        var (store, server, _) = Store();
        var plain = Encoding.UTF8.GetBytes("a model from elsewhere");
        server.Files["other-v1.tzf"] = plain;
        var file = new OfflineModelFile("other.tzf", plain.Length, Convert.ToHexString(SHA256.HashData(plain)),
            "https://example.org/models/other-v1.tzf");

        await store.DownloadAsync(file);

        Assert.True(store.IsInstalled(file));
        Assert.Equal("a model from elsewhere", File.ReadAllText(store.PathOf(file)));
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Fact]
    public void Each_language_has_a_usual_model_and_an_unknown_choice_falls_back_to_it()
    {
        var settings = new AppSettings { TypingLanguage = "fa" };
        Assert.Equal(OfflineModels.Standard, OfflineModels.Active(settings).Id);

        settings.ChooseOfflineModel("fa", OfflineModels.Formal);
        Assert.Equal("en-fa.tzf", OfflineModels.Active(settings).File.FileName);

        settings.ChooseOfflineModel("fa", "RetiredModel");
        Assert.Equal(OfflineModels.Standard, OfflineModels.Active(settings).Id);

        settings.ChooseOfflineModel("fa", OfflineModels.Formal);
        settings.TypingLanguage = "en";                             // the choice is Persian's alone
        Assert.Equal(OfflineModels.Standard, OfflineModels.Active(settings).Id);
        settings.TypingLanguage = "xx";
        Assert.Null(OfflineModels.Active(settings));
    }

    private sealed class Progress : IProgress<double>
    {
        private readonly Action<double> _report;
        public Progress(Action<double> report) => _report = report;
        public void Report(double value) => _report(value);
    }

    #endregion

    #region The engine

    /// <summary>Stands in for cloudict-asr: answers commands and lets a test speak.</summary>
    private sealed class Host : IAsrHost
    {
        public readonly List<string> Sent = new();
        public bool Microphone = true;
        public bool Disposed;
        public string Model;
        public int ProcessId => 4242;
        public bool HasExited { get; private set; }
        public event Action<string> LineReceived;
        public event Action Exited;

        public void Begin() => Say(new { @event = "ready" });

        public void Send(string line)
        {
            var cmd = (string)JObject.Parse(line)["cmd"];
            Sent.Add(cmd);
            if (cmd == "load") Model = Path.GetFileName((string)JObject.Parse(line)["model"]);
            if (cmd == "load") Say(new { @event = "loaded", lang = "fa" });
            if (cmd == "start")
            {
                if (Microphone) Say(new { @event = "listening", device = "test", rate = 48000 });
                else Say(new { @event = "error", code = "no-microphone", message = "none" });
            }
            if (cmd == "stop") Say(new { @event = "stopped", ms = 1000 });
        }

        public void Commit(long ms, params (string Text, double Start, double End)[] words) =>
            Say(new { @event = "commit", ms, words = words.Select(w => new { t = w.Text, s = w.Start, e = w.End }) });

        // As the helper does it: the error, then the last words settled and "stopped".
        public void Lose()
        {
            Say(new { @event = "error", code = "microphone", message = "unplugged" });
            Say(new { @event = "stopped", ms = 1000 });
        }

        public void Crash()
        {
            HasExited = true;
            Exited?.Invoke();
        }

        private void Say(object message) => LineReceived?.Invoke(Newtonsoft.Json.JsonConvert.SerializeObject(message));

        public void Dispose()
        {
            Disposed = true;
            HasExited = true;
        }
    }

    private OfflineSpeechEngine Engine(List<Host> hosts, AppSettings settings, List<string> statuses = null, bool microphone = true)
    {
        var model = Describe("fa.tzf", Gzip("m"));
        var voice = Describe("vad.onnx", Gzip("v"));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "fa.tzf"), "m");
        File.WriteAllText(Path.Combine(_folder, "vad.onnx"), "v");
        File.WriteAllText(Path.Combine(_folder, "formal.tzf"), "f");
        var formal = Describe("formal.tzf", Gzip("f"));
        var store = new OfflineModelStore(_folder, null, voice);
        var engine = new OfflineSpeechEngine(store, () => settings, () =>
        {
            var host = new Host { Microphone = microphone };
            hosts.Add(host);
            return host;
        }, s => s.TypingLanguage != "fa" ? null : s.OfflineModelIdFor("fa") == OfflineModels.Formal ? formal : model);
        engine.StatusChanged += (_, e) => statuses?.Add(e.MessageKey);
        return engine;
    }

    private static AppSettings Persian() => new() { TypingLanguage = "fa", PrioritizeSpeech = false };

    [Fact]
    public async Task Listens_reads_clears_and_stops()
    {
        var hosts = new List<Host>();
        using var engine = Engine(hosts, Persian());
        var live = "";
        engine.LiveTextChanged += (_, text) => live = text;

        Assert.True(await engine.StartListeningAsync());
        Assert.True(await engine.IsMicrophoneOnAsync());

        hosts[0].Commit(1000, ("سلام", 0.2, 0.6));
        Assert.Equal("سلام", await engine.ReadRecognizedTextAsync());
        Assert.Equal("سلام", live);

        var reset = await engine.ResetMicrophoneAsync();
        Assert.True(reset.Listening);
        hosts[0].Commit(2000, ("دنیا", 1.2, 1.6));
        Assert.Equal("", await engine.ReadRecognizedTextAsync());       // seen empty once
        Assert.Equal("دنیا", await engine.ReadRecognizedTextAsync());

        Assert.True(await engine.StopListeningAsync());
        Assert.False(await engine.IsMicrophoneOnAsync());
        Assert.Equal(PageStopKind.Unknown, await engine.ClassifyPageStopAsync());
        Assert.Single(hosts);
        Assert.Equal(new[] { "load", "start", "stop" }, hosts[0].Sent);
    }

    [Fact]
    public async Task A_lost_microphone_is_a_fault_and_a_reset_restarts_it()
    {
        var hosts = new List<Host>();
        var statuses = new List<string>();
        using var engine = Engine(hosts, Persian(), statuses);
        await engine.StartListeningAsync();

        hosts[0].Lose();

        Assert.Contains("Offline_St_MicError_Fmt", statuses);
        Assert.False(await engine.IsMicrophoneOnAsync());
        Assert.Equal(PageStopKind.Fault, await engine.ClassifyPageStopAsync());

        Assert.True((await engine.ResetMicrophoneAsync()).Listening);
        Assert.Single(hosts);                                   // same helper, microphone reopened
        Assert.Equal(new[] { "load", "start", "start" }, hosts[0].Sent);
    }

    [Fact]
    public async Task A_crashed_engine_is_started_again()
    {
        var hosts = new List<Host>();
        using var engine = Engine(hosts, Persian());
        await engine.StartListeningAsync();

        hosts[0].Crash();
        Assert.False(await engine.IsMicrophoneOnAsync());
        Assert.Equal(PageStopKind.Fault, await engine.ClassifyPageStopAsync());

        Assert.True((await engine.ResetMicrophoneAsync()).Listening);
        Assert.Equal(2, hosts.Count);
        Assert.Contains("load", hosts[1].Sent);
    }

    [Fact]
    public async Task Choosing_another_model_loads_it_in_place_of_the_first()
    {
        var hosts = new List<Host>();
        var settings = Persian();
        using var engine = Engine(hosts, settings);
        await engine.StartListeningAsync();
        await engine.StopListeningAsync();

        settings.ChooseOfflineModel("fa", OfflineModels.Formal);
        Assert.True(await engine.StartListeningAsync());

        Assert.Equal(new[] { "fa.tzf", "formal.tzf" }, hosts.Select(h => h.Model));
        Assert.True(hosts[0].Disposed);
        hosts[0].Commit(1000, ("قدیمی", 0.2, 0.6));                 // a late line from the old one
        hosts[1].Commit(1000, ("تازه", 0.2, 0.6));
        Assert.Equal("تازه", await engine.ReadRecognizedTextAsync());
    }

    [Fact]
    public async Task Punctuation_is_left_out_unless_asked_for()
    {
        var hosts = new List<Host>();
        var settings = Persian();
        using var engine = Engine(hosts, settings);
        await engine.StartListeningAsync();
        hosts[0].Commit(1000, ("سلام،", 0.2, 0.6), ("خوبی؟", 0.7, 1.1));
        Assert.Equal("سلام خوبی", await engine.ReadRecognizedTextAsync());

        settings.AutoPunctuation = true;
        await engine.StopListeningAsync();
        await engine.StartListeningAsync();
        hosts[0].Commit(1000, ("سلام،", 0.2, 0.6), ("خوبی؟", 0.7, 1.1));
        Assert.Equal("سلام، خوبی؟", await engine.ReadRecognizedTextAsync());
    }

    [Fact]
    public async Task No_microphone_and_no_model_are_reported()
    {
        var statuses = new List<string>();
        using var engine = Engine(new List<Host>(), Persian(), statuses, microphone: false);
        Assert.False(await engine.StartListeningAsync());
        Assert.Contains("Offline_St_NoMicrophone", statuses);

        var english = new AppSettings { TypingLanguage = "en" };
        using var other = Engine(new List<Host>(), english, statuses);
        Assert.False(await other.StartListeningAsync());
        Assert.Contains("Offline_St_NoModelForLanguage", statuses);
    }

    #endregion

    #region Dictating through the session

    private sealed class Output : IDictationOutput
    {
        public string FinalText { get; set; } = "";
        public int CaretIndex { get; set; }
        public void FocusFinalText() { }
    }

    private sealed class Injector : ITextInjector
    {
        private readonly StringBuilder _typed = new();
        public string Text { get { lock (_typed) return _typed.ToString(); } }
        public Action<string> Typing;
        public bool IsAvailable => true;
        public string UnavailableReasonKey => null;
        public string BackendName => "test";
        public void TypeText(string text) { Typing?.Invoke(text); lock (_typed) _typed.Append(text); }
        public void SendKey(InjectedKey key) => TypeText("[" + key + "]");
        public void SendChord(InjectedKey key, KeyModifiers modifiers) { }
        public void Refresh() { }
        public void Dispose() { }
    }

    private static async Task Until(Func<bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!predicate() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(predicate(), "Timed out waiting for the session");
    }

    [Fact]
    public async Task Words_and_commands_reach_the_target_across_pauses_without_repeats()
    {
        var hosts = new List<Host>();
        var settings = Persian();
        settings.ProcessDelayMs = 60;
        settings.WordByWordDelayMs = 60;
        settings.TransferStartDelayMs = 60;
        settings.InactivityDelayMs = 400;
        settings.AutoPunctuation = true;
        using var engine = Engine(hosts, settings);
        var injector = new Injector();
        using var session = new DictationSession(engine, injector, () => settings, new Output()) { IsLiveTransfer = true };
        session.UpdateCommands(new VoiceCommandProcessor(AppSettings.GetDefaultCommands(), injector, ignorePunctuation: true));

        Assert.True(await session.StartAsync());
        hosts[0].Commit(2000, ("سلام،", 0.2, 0.6), ("ویرگول", 0.7, 1.0), ("خوبی.", 1.1, 1.5));
        await Until(() => injector.Text == "سلام ، خوبی.");

        // A pause long enough for the session to reset, then the same words as before and Enter.
        await Task.Delay(900);
        hosts[0].Commit(6000, ("سلام،", 4.0, 4.4), ("اینتر.", 4.5, 4.9));
        await Until(() => injector.Text == "سلام ، خوبی. سلام،[Enter]");

        await session.StopAsync();
        Assert.Single(hosts);
    }

    #endregion
}
