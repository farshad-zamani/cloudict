using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cloudict.Speech
{
    /// <summary>The names the speech engines are stored under in the settings.</summary>
    public static class SpeechEngines
    {
        /// <summary>Google Translate's voice input in a helper browser.</summary>
        public const string GoogleTranslate = "GoogleTranslate";

        /// <summary>On this computer, with the tinyasr engine; no browser, no connection.</summary>
        public const string Offline = "Offline";

        public static bool IsOffline(string engine) =>
            string.Equals(engine, Offline, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Hands every call to whichever engine the user has chosen, so one
    /// <see cref="DictationSession"/> serves them all. Switch only while dictation is stopped.
    /// </summary>
    public sealed class SwitchingSpeechEngine : ISpeechEngine
    {
        private readonly Func<ISpeechEngine> _current;

        public SwitchingSpeechEngine(Func<ISpeechEngine> current) =>
            _current = current ?? throw new ArgumentNullException(nameof(current));

        private ISpeechEngine Current => _current();

        public Task<bool> OpenBrowserAsync(CancellationToken ct = default) => Current.OpenBrowserAsync(ct);
        public Task<bool> StartListeningAsync() => Current.StartListeningAsync();
        public Task<bool> StopListeningAsync() => Current.StopListeningAsync();
        public Task<bool?> IsMicrophoneOnAsync() => Current.IsMicrophoneOnAsync();
        public Task<PageStopKind> ClassifyPageStopAsync() => Current.ClassifyPageStopAsync();
        public Task<string> ReadRecognizedTextAsync() => Current.ReadRecognizedTextAsync();
        public Task<string> ClearSourceTextAsync() => Current.ClearSourceTextAsync();
        public Task<MicResetResult> ResetMicrophoneAsync() => Current.ResetMicrophoneAsync();
        public string RecognitionUnreachableKey => Current.RecognitionUnreachableKey;
        public string MicrophoneLostKey => Current.MicrophoneLostKey;
    }
}
