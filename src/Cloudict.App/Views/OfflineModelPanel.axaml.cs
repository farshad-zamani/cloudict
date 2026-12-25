using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cloudict.App.Services;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Views
{
    public partial class OfflineModelPanel : UserControl
    {
        private string _language;
        private OfflineModel _model;
        private bool _selectable;

        public OfflineModelPanel()
        {
            InitializeComponent();
            AttachedToVisualTree += (_, _) => { AppServices.ModelDownloads.Changed += Refresh; Refresh(); };
            DetachedFromVisualTree += (_, _) => AppServices.ModelDownloads.Changed -= Refresh;
        }

        /// <summary>Whether an installed model can be removed from here.</summary>
        public bool CanDelete { get; set; }

        /// <summary>Whether there is nothing to show for a model that is ready to use.</summary>
        public bool HideWhenInstalled { get; set; }

        public OfflineModel Model => _model;

        /// <summary>Whether the user picked this model among its language's.</summary>
        public bool IsChosen
        {
            get => RbChosen.IsChecked == true;
            set => RbChosen.IsChecked = value;
        }

        public event EventHandler Chosen;

        /// <summary>Shows a language's model; null when the language has none.</summary>
        /// <param name="selectable">One of several to pick from: shown with its name and purpose.</param>
        public void Show(string language, OfflineModel model, bool selectable = false)
        {
            _language = language;
            _model = model;
            _selectable = selectable && model != null;

            RbChosen.IsVisible = TxtHint.IsVisible = _selectable;
            TxtState.Margin = new Thickness(_selectable ? 28 : 0, 0, 0, 0);
            if (_selectable)
            {
                RbChosen.GroupName = "offline-model";
                RbChosen.Content = Loc.Get(model.NameKey);
                TxtHint.Text = Loc.Get(model.HintKey);
            }

            Refresh();
        }

        public void Refresh()
        {
            if (_language == null) return;

            var downloads = AppServices.ModelDownloads;
            var name = DictationLanguages.ModelName(_language, _model);
            var installed = _model != null && downloads.Store.IsInstalled(_model.File);
            var progress = _model == null ? null : downloads.ProgressOf(_model.File);
            var downloading = progress != null;

            IsVisible = !(HideWhenInstalled && installed);
            Progress.IsVisible = downloading;
            Progress.Value = progress ?? 0;
            BtnAction.IsVisible = _model != null && (downloading || !installed || CanDelete);
            BtnAction.Classes.Set("accent", !installed && !downloading);
            BtnAction.Classes.Set("subtle", installed || downloading);
            BtnAction.Content = Loc.Get(downloading ? "Offline_Model_Cancel"
                : installed ? "Offline_Model_Delete" : "Offline_Model_Download");
            AutomationProperties.SetName(BtnAction, $"{BtnAction.Content} — {name}");

            var error = _model == null ? null : downloads.ErrorOf(_model.File);
            TxtState.Text = _model == null ? Loc.Get("Offline_Model_Unsupported", name)
                : downloading ? Loc.Get("Offline_Model_Downloading", name, (int)(progress * 100))
                : error != null && !installed ? Loc.Get("Offline_Model_Failed", error)
                : _selectable ? installed
                    ? Loc.Get("Offline_Model_Ready")
                    : Loc.Get("Offline_Model_Size", Megabytes(downloads.Store.BytesToDownload(_model.File)))
                : installed ? Loc.Get("Offline_Model_Installed", name)
                : Loc.Get("Offline_Model_Missing", name, Megabytes(downloads.Store.BytesToDownload(_model.File)));
        }

        private static long Megabytes(long bytes) => (long)Math.Ceiling(bytes / 1_000_000.0);

        private void OnChosenChanged(object sender, RoutedEventArgs e)
        {
            if (IsChosen) Chosen?.Invoke(this, EventArgs.Empty);
        }

        private async void OnActionClick(object sender, RoutedEventArgs e)
        {
            if (_model == null) return;

            var downloads = AppServices.ModelDownloads;
            if (downloads.ProgressOf(_model.File) != null) downloads.Cancel(_model.File);
            else if (downloads.Store.IsInstalled(_model.File)) downloads.Delete(_model.File);
            else await downloads.DownloadAsync(_model.File);
        }
    }
}
