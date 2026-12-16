using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Cloudict.Abstractions;

namespace Cloudict.Platform.Windows
{
    /// <summary>
    /// Puts the helper browser first in the queue for the processor, and keeps Wi-Fi from pausing
    /// the connection, while dictation runs. See <see cref="ISpeechPriority"/> for what it does not
    /// do and why.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WindowsSpeechPriority : ISpeechPriority
    {
        private readonly object _gate = new object();
        private bool _lowLatency;

        public bool IsSupported => true;

        /// <summary>
        /// Above normal, never higher. "High" would let a misbehaving page starve the user's own
        /// applications — including the one being dictated into — and needs no more than this to win
        /// against background work.
        /// </summary>
        public void BoostProcessTree(int rootProcessId)
        {
            if (rootProcessId <= 0) return;

            try
            {
                foreach (var (pid, exe) in Descendants(rootProcessId))
                    if (IsHelperExecutable(exe)) Boost(pid);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("SpeechPriority", $"could not raise the helper's priority: {ex.GetType().Name}");
            }
        }

        private static void Boost(int pid)
        {
            var handle = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (handle == IntPtr.Zero) return;

            try
            {
                // Only ever upwards: a process already above normal (or one the user raised by hand)
                // is left as it is.
                var current = GetPriorityClass(handle);
                if (current == NORMAL_PRIORITY_CLASS || current == BELOW_NORMAL_PRIORITY_CLASS || current == IDLE_PRIORITY_CLASS)
                    SetPriorityClass(handle, ABOVE_NORMAL_PRIORITY_CLASS);

                // Out of Windows 11's "efficiency mode" (EcoQoS). Windows applies it to processes
                // whose windows are not in front — which the helper never is — and it slows their
                // threads to save power: the audio service and the page among them.
                var state = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                    ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                    StateMask = 0
                };
                SetProcessInformation(handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
            }
            finally { CloseHandle(handle); }
        }

        /// <summary>
        /// Only the browser and its driver. Chrome also starts programs of other kinds underneath
        /// itself — its updater was seen there during testing, and a console host belongs to the
        /// driver — and none of those should run ahead of the user's own applications.
        /// </summary>
        private static bool IsHelperExecutable(string exe)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(exe ?? string.Empty);
            return name.Equals("chrome", StringComparison.OrdinalIgnoreCase)
                   || name.Equals("msedge", StringComparison.OrdinalIgnoreCase)
                   || name.Equals("chromedriver", StringComparison.OrdinalIgnoreCase)
                   || name.Equals("msedgedriver", StringComparison.OrdinalIgnoreCase)
                   || name.Equals("cloudict-asr", StringComparison.OrdinalIgnoreCase);   // offline engine
        }

        /// <summary>The root and every process below it, by parent id, from one snapshot.</summary>
        private static List<(int Pid, string Exe)> Descendants(int root)
        {
            var children = new Dictionary<int, List<int>>();
            var names = new Dictionary<int, string>();

            var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snapshot == IntPtr.Zero || snapshot == INVALID_HANDLE_VALUE) return new List<(int, string)>();

            try
            {
                var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                if (Process32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        var parent = (int)entry.th32ParentProcessID;
                        names[(int)entry.th32ProcessID] = entry.szExeFile;
                        if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<int>();
                        list.Add((int)entry.th32ProcessID);
                    }
                    while (Process32NextW(snapshot, ref entry));
                }
            }
            finally { CloseHandle(snapshot); }

            var result = new List<(int, string)>();
            var seen = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(root);

            while (queue.Count > 0)
            {
                var pid = queue.Dequeue();
                if (!seen.Add(pid)) continue;   // a recycled id can make a loop; never twice
                result.Add((pid, names.TryGetValue(pid, out var exe) ? exe : null));

                if (children.TryGetValue(pid, out var list))
                    foreach (var child in list) queue.Enqueue(child);
            }

            return result;
        }

        /// <summary>
        /// Windows' "media streaming mode": the Wi-Fi driver stops background scanning for other
        /// networks, each scan being a gap of 100 ms or more in which nothing is sent or received.
        /// It has no effect on a wired connection. The engine switches it off again when dictation
        /// stops and when the helper browser closes.
        /// </summary>
        public void SetLowLatencyNetwork(bool enabled)
        {
            lock (_gate)
            {
                if (_lowLatency == enabled) return;

                try
                {
                    var hr = SetSocketMediaStreamingMode(enabled);
                    if (hr < 0)
                    {
                        DiagnosticLog.Write("SpeechPriority", $"media streaming mode {(enabled ? "on" : "off")} refused (0x{hr:X8})");
                        return;
                    }

                    _lowLatency = enabled;
                    DiagnosticLog.Write("SpeechPriority", $"low-latency network {(enabled ? "on" : "off")}");
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    // Not on this edition of Windows; nothing to undo either.
                }
            }
        }

        #region Native

        private const uint PROCESS_SET_INFORMATION = 0x0200;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        private const uint IDLE_PRIORITY_CLASS = 0x0040;
        private const uint BELOW_NORMAL_PRIORITY_CLASS = 0x4000;
        private const uint NORMAL_PRIORITY_CLASS = 0x0020;
        private const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x8000;

        private const int ProcessPowerThrottling = 4;
        private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_POWER_THROTTLING_STATE
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetPriorityClass(IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(IntPtr process, int infoClass,
            ref PROCESS_POWER_THROTTLING_STATE info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        [DllImport("Windows.Networking.dll", ExactSpelling = true)]
        private static extern int SetSocketMediaStreamingMode([MarshalAs(UnmanagedType.Bool)] bool value);

        #endregion
    }
}
