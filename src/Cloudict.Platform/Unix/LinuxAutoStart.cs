using System;
using System.IO;
using Cloudict.Abstractions;

namespace Cloudict.Platform.Unix
{
    /// <summary>A desktop entry in the user's autostart folder, as the XDG autostart specification has it.</summary>
    internal sealed class LinuxAutoStart : IAutoStart
    {
        private readonly string _file;
        private readonly string _entry;

        // An AppImage runs from a mount that is gone when it exits; APPIMAGE is the file itself.
        public LinuxAutoStart()
            : this(ConfigHome(), Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath) { }

        internal LinuxAutoStart(string configHome, string executable)
        {
            _file = Path.Combine(configHome, "autostart", "cloudict.desktop");
            _entry = $"""
                [Desktop Entry]
                Type=Application
                Name=Cloudict
                Exec="{executable}" {AutoStartArgument.InTray}
                Icon=cloudict
                X-GNOME-Autostart-enabled=true

                """.ReplaceLineEndings("\n");
        }

        private static string ConfigHome()
        {
            var home = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return string.IsNullOrWhiteSpace(home)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
                : home;
        }

        public bool IsSupported => true;

        public bool IsEnabled
        {
            get
            {
                if (!File.Exists(_file)) return false;

                // Desktop settings switch an entry off by editing it rather than removing it.
                var text = File.ReadAllText(_file);
                return !text.Contains("X-GNOME-Autostart-enabled=false", StringComparison.OrdinalIgnoreCase)
                       && !text.Contains("Hidden=true", StringComparison.OrdinalIgnoreCase);
            }
        }

        public void Set(bool enabled)
        {
            if (!enabled)
            {
                if (File.Exists(_file)) File.Delete(_file);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, _entry);
        }

        public void Refresh()
        {
            if (!IsEnabled) return;

            var quoted = File.ReadAllText(_file).Split('"');
            if (quoted.Length < 3 || !File.Exists(quoted[1])) File.WriteAllText(_file, _entry);
        }
    }
}
