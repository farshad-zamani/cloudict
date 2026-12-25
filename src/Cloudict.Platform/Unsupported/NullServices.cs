using System;
using Cloudict.Abstractions;

namespace Cloudict.Platform.Unsupported
{
    /// <summary>
    /// Stand-ins for capabilities not yet implemented on a platform.
    ///
    /// <para>These deliberately do nothing and say so, rather than throwing. A missing capability is
    /// a normal condition — Wayland has no key-injection API, macOS withholds one until the user
    /// grants Accessibility — and the application is expected to keep running and explain itself.
    /// Each carries a localization key so the UI can tell the user exactly what is unavailable and
    /// what to do about it, which is the difference between "this app is broken" and "this app needs
    /// one permission".</para>
    ///
    /// <para>They are replaced by real implementations as the Linux and macOS milestones land.</para>
    /// </summary>
    internal sealed class NullTextInjector : ITextInjector
    {
        public NullTextInjector(string reasonKey) => UnavailableReasonKey = reasonKey;

        public string BackendName => "none";

        public bool IsAvailable => false;
        public string UnavailableReasonKey { get; }

        public void TypeText(string text) { }
        public void SendKey(InjectedKey key) { }
        public void SendChord(InjectedKey key, KeyModifiers modifiers) { }
        public void Refresh() { }
        public void Dispose() { }
    }

    internal sealed class NullGlobalHotkeys : IGlobalHotkeys
    {
        public NullGlobalHotkeys(string reasonKey) => UnsupportedReasonKey = reasonKey;

        public bool IsSupported => false;
        public string UnsupportedReasonKey { get; }

        public void Attach(IntPtr nativeWindowHandle) { }
        public bool Register(HotkeyBinding binding, Action onPressed) => false;
        public void UnregisterAll() { }
        public void Dispose() { }
    }

    /// <summary>
    /// No way to read another application's caret. Dictation then decides spacing from what it
    /// typed itself, which is exactly how it behaves on Windows in an application that does not
    /// expose its text.
    /// </summary>
    internal sealed class NullCaretContext : ICaretContext
    {
        public CaretProbe ProbeCharBeforeCaret() => CaretProbe.Unknown;
        public long ForegroundWindowId() => 0;
    }

    internal sealed class NullAutoStart : IAutoStart
    {
        public bool IsSupported => false;
        public bool IsEnabled => false;
        public void Set(bool enabled) { }
        public void Refresh() { }
    }

    internal sealed class NullKeyboardLayout : IKeyboardLayout
    {
        public bool IsSupported => false;
        public bool TrySwitchTo(string languageCode) => false;
        public string GetCurrentLanguage() => null;
    }

    internal sealed class NullMicrophoneMonitor : IMicrophoneMonitor
    {
        public bool IsSupported => false;

        /// <summary>
        /// Always false. The status light falls back to the app's own dictation state, which is
        /// accurate enough for its purpose.
        /// </summary>
        public bool IsMicrophoneInUse() => false;

        public void Dispose() { }
    }

    /// <summary>
    /// System-audio capture on a platform that has no implementation yet. Reports itself
    /// unsupported so the button explains itself instead of failing when pressed.
    /// </summary>
    internal sealed class NullAudioRouting : IAudioRouting
    {
        public bool IsSupported => false;
        public bool IsActive => false;
        public float CurrentLevel => -1f;

        public AudioRoutingStatus Probe() => new AudioRoutingStatus
        {
            State = AudioRoutingState.Unsupported,
            MessageKey = "SystemAudio_Unsupported"
        };

        public AudioRoutingStatus Enable() => Probe();
        public void Disable() { }
        public void RecoverInterruptedSession() { }
        public void Dispose() { }
    }

    /// <summary>
    /// Linux and macOS: raising a process above normal needs root there, and neither has an
    /// equivalent of Windows' Wi-Fi media streaming mode that an application can ask for.
    /// </summary>
    internal sealed class NullSpeechPriority : ISpeechPriority
    {
        public bool IsSupported => false;
        public void BoostProcessTree(int rootProcessId) { }
        public void SetLowLatencyNetwork(bool enabled) { }
    }
}
