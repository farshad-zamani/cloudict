using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Cloudict.Speech.Offline
{
    /// <summary>The running recognition helper: lines in, lines out.</summary>
    internal interface IAsrHost : IDisposable
    {
        int ProcessId { get; }
        bool HasExited { get; }
        void Send(string line);
        event Action<string> LineReceived;
        event Action Exited;

        /// <summary>Starts reading; call once the events are wired.</summary>
        void Begin();
    }

    /// <summary>
    /// <c>cloudict-asr</c> as a child process. It exits by itself when its input closes, so it never
    /// outlives Cloudict, even one that was killed.
    /// </summary>
    internal sealed class AsrProcess : IAsrHost
    {
        private readonly Process _process;
        private readonly object _input = new();

        public AsrProcess(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("The offline engine is missing.", path);

            var start = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(path)
            };

            _process = new Process { StartInfo = start, EnableRaisingEvents = true };
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) LineReceived?.Invoke(e.Data); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) DiagnosticLog.Write("cloudict-asr", e.Data); };
            _process.Exited += (_, _) => Exited?.Invoke();
            _process.Start();
        }

        public event Action<string> LineReceived;
        public event Action Exited;

        public int ProcessId => _process.Id;

        public bool HasExited
        {
            get
            {
                try { return _process.HasExited; }
                catch (InvalidOperationException) { return true; }
            }
        }

        public void Begin()
        {
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public void Send(string line)
        {
            lock (_input)
            {
                _process.StandardInput.WriteLine(line);
                _process.StandardInput.Flush();
            }
        }

        public void Dispose()
        {
            try
            {
                lock (_input) _process.StandardInput.Close();
                if (!_process.WaitForExit(2000)) _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                Debug.WriteLine($"[AsrProcess] {ex.Message}");
            }
            finally
            {
                _process.Dispose();
            }
        }
    }
}
