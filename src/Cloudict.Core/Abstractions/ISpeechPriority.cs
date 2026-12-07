namespace Cloudict.Abstractions
{
    /// <summary>
    /// Gives the helper browser's recognition the machine's attention while dictation is running.
    ///
    /// <para>Two levers, both of which an ordinary user account may pull. The helper's processes —
    /// the driver, the browser and everything the browser started: its audio-capture service, its
    /// network service, the page — are scheduled ahead of normal programs and kept out of the
    /// operating system's power-saving throttle, so the audio is captured, encoded and sent without
    /// waiting behind whatever else is busy. And on a Wi-Fi connection the adapter is asked to stop
    /// its periodic background scans, each of which silences the link for a tenth of a second or
    /// more: a gap voice-over-IP applications avoid in exactly this way.</para>
    ///
    /// <para>What it deliberately does not do: change other programs' network use, or anything
    /// that needs administrator rights. Windows has no per-application bandwidth priority an
    /// ordinary account can set; its QoS policies need an administrator and only mark packets,
    /// which home routers and providers generally ignore.</para>
    /// </summary>
    public interface ISpeechPriority
    {
        /// <summary>False where nothing can be done on this platform.</summary>
        bool IsSupported { get; }

        /// <summary>
        /// Raises the scheduling priority of <paramref name="rootProcessId"/> and every process
        /// descended from it. Safe to call repeatedly: processes the browser starts later — the
        /// audio service appears only when the microphone first opens — are picked up on the next
        /// call.
        /// </summary>
        void BoostProcessTree(int rootProcessId);

        /// <summary>
        /// Low-latency network mode on or off. Machine-wide while on, which is why it is switched on
        /// only while dictation is actually running and off again when it stops.
        /// </summary>
        void SetLowLatencyNetwork(bool enabled);
    }
}
