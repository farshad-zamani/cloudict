using System;
using System.IO;
using System.Runtime.Versioning;
using Cloudict.Abstractions;
using Microsoft.Win32;

namespace Cloudict.Platform.Windows
{
    /// <summary>
    /// The current user's Run key, which needs no administrator rights and is what Task Manager's
    /// "Startup apps" page shows. Switching a program off on that page leaves its Run entry alone and
    /// marks it in StartupApproved, so both are read.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WindowsAutoStart : IAutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        private readonly string _name;
        private readonly string _command;

        public WindowsAutoStart() : this("Cloudict", Environment.ProcessPath) { }

        internal WindowsAutoStart(string name, string executable)
        {
            _name = name;
            _command = $"\"{executable}\" {AutoStartArgument.InTray}";
        }

        public bool IsSupported => true;

        public bool IsEnabled
        {
            get
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey);
                if (run?.GetValue(_name) is not string) return false;

                // Even first byte: allowed. Odd: switched off in Task Manager or Settings.
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return approved?.GetValue(_name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
        }

        public void Set(bool enabled)
        {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) run.SetValue(_name, _command);
                else run.DeleteValue(_name, throwOnMissingValue: false);
            }

            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(_name, throwOnMissingValue: false);
        }

        public void Refresh()
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(_name) is not string current) return;

            var quoted = current.Split('"');
            if (quoted.Length < 3 || !File.Exists(quoted[1])) run.SetValue(_name, _command);
        }
    }
}
