using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Services
{
    /// <summary>
    /// The model downloads under way, for every place that shows them: the main window, the model
    /// list and the shortcut list can all show the same file. For the UI thread only.
    /// </summary>
    internal sealed class ModelDownloads
    {
        private readonly OfflineModelStore _store;
        private readonly Dictionary<OfflineModelFile, (CancellationTokenSource Cancel, double Progress)> _running = new();
        private readonly Dictionary<OfflineModelFile, string> _errors = new();

        public ModelDownloads(OfflineModelStore store)
        {
            _store = store;
            _store.Changed += (_, _) => Dispatcher.UIThread.Post(() => Changed?.Invoke());
        }

        public OfflineModelStore Store => _store;

        /// <summary>A model was downloaded or removed, or a download moved on.</summary>
        public event Action Changed;

        /// <summary>From 0 to 1 while the model is being downloaded, else null.</summary>
        public double? ProgressOf(OfflineModelFile model) =>
            _running.TryGetValue(model, out var download) ? download.Progress : null;

        /// <summary>Why the model's last download failed, or null.</summary>
        public string ErrorOf(OfflineModelFile model) => _errors.GetValueOrDefault(model);

        public void Cancel(OfflineModelFile model)
        {
            if (_running.TryGetValue(model, out var download)) download.Cancel.Cancel();
        }

        public async Task DownloadAsync(OfflineModelFile model)
        {
            if (_running.ContainsKey(model)) return;

            using var cancel = new CancellationTokenSource();
            _running[model] = (cancel, 0);
            _errors.Remove(model);
            Changed?.Invoke();

            var progress = new Progress<double>(value =>
            {
                if (!_running.TryGetValue(model, out var download) || download.Cancel != cancel) return;
                _running[model] = (cancel, value);
                Changed?.Invoke();
            });

            try
            {
                await _store.DownloadAsync(model, progress, cancel.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ModelDownloads] {model.FileName}: {ex}");
                _errors[model] = ex.Message;
            }
            finally
            {
                _running.Remove(model);
                Changed?.Invoke();
            }
        }

        public void Delete(OfflineModelFile model) => _store.Delete(model);
    }
}
