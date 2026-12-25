namespace Cloudict.Abstractions
{
    /// <summary>
    /// Starts Cloudict with the computer, in the system tray.
    ///
    /// <para>The operating system's own list of startup programs is the only record of it: the user
    /// can switch Cloudict off there as well, and a second copy in Cloudict's settings would then say
    /// something that is no longer true.</para>
    /// </summary>
    public interface IAutoStart
    {
        bool IsSupported { get; }

        bool IsEnabled { get; }

        /// <summary>Switches it on or off. Throws when the system refuses.</summary>
        void Set(bool enabled);

        /// <summary>Points the entry at this copy of Cloudict when the one it names is gone, as after an
        /// update installed elsewhere. An entry that still works is left alone.</summary>
        void Refresh();
    }

    /// <summary>The command-line argument the startup entry runs Cloudict with.</summary>
    public static class AutoStartArgument
    {
        /// <summary>Start in the system tray, without showing the window.</summary>
        public const string InTray = "--tray";
    }
}
