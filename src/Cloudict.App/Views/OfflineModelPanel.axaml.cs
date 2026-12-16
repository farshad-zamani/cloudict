using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cloudict.App.Services;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Views
{
    public partial class OfflineModelPanel : UserControl
    {
        private OfflineModelStore _store;
        private string _language;
        private CancellationTokenSource _download;
        private string _downloading;
        private string _error;

        public OfflineModelPanel() => InitializeComponent();

        /// <summary>Whether an installed model can be removed from here.</summary>
        public bool CanDelete { get; set; }

        public void Show(OfflineModelStore store, string language)
        {
            if (language != _language) _error = null;
            _store = store;
            _language = language;
            Refresh();
        }

        public void Refresh()
        {
            if (_store == null) return;

            var name = DictationLanguages.Name(_language);
            var downloading = _downloading == _language;
            var installed = _store.IsInstalled(_language);
            var supported = _store.ModelFor(_language) != null;

            Progress.IsVisible = downloading;
            BtnAction.IsVisible = supported && (downloading || !installed || CanDelete);
            BtnAction.IsEnabled = downloading || _downloading == null;
            BtnAction.Classes.Set("accent", !installed && !downloading);
            BtnAction.Classes.Set("subtle", installed || downloading);
            BtnAction.Content = Loc.Get(downloading ? "Offline_Model_Cancel"
                : installed ? "Offline_Model_Delete" : "Offline_Model_Download");

            if (downloading) return;    // the progress callback writes the text

            TxtState.Text = !supported ? Loc.Get("Offline_Model_Unsupported", name)
                : installed ? Loc.Get("Offline_Model_Installed", name)
                : _error != null ? Loc.Get("Offline_Model_Failed", _error)
                : Loc.Get("Offline_Model_Missing", name, Megabytes(_store.BytesToDownload(_language)));
        }

        private static long Megabytes(long bytes) => (long)Math.Ceiling(bytes / 1_000_000.0);

        private async void OnActionClick(object sender, RoutedEventArgs e)
        {
            if (_store == null) return;

            if (_downloading == _language)
            {
                _download?.Cancel();
                return;
            }

            if (_store.IsInstalled(_language))
            {
                _store.Delete(_language);
                Refresh();
                return;
            }

            var language = _language;
            _downloading = language;
            _error = null;
            _download = new CancellationTokenSource();
            var progress = new Progress<double>(value =>
            {
                if (_downloading != language) return;
                Progress.Value = value;
                if (_language == language)
                    TxtState.Text = Loc.Get("Offline_Model_Downloading",
                        DictationLanguages.Name(language), (int)(value * 100));
            });

            Progress.Value = 0;
            Refresh();

            try
            {
                await _store.DownloadAsync(language, progress, _download.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"[OfflineModelPanel] download: {ex}");
                _error = ex.Message;
            }
            finally
            {
                _downloading = null;
                _download.Dispose();
                _download = null;
                Refresh();
            }
        }
    }
}
