using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cloudict.App.Services;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Views
{
    public partial class ModelShortcutRow : UserControl
    {
        private static readonly List<(string Language, OfflineModel Model)> Models =
            DictationLanguages.All.SelectMany(l => OfflineModels.For(l.Code).Select(m => (l.Code, m))).ToList();

        /// <summary>For the XAML loader; the settings window passes the shortcut to show.</summary>
        public ModelShortcutRow() : this(new ModelShortcut()) { }

        public ModelShortcutRow(ModelShortcut shortcut)
        {
            InitializeComponent();

            if (OperatingSystem.IsMacOS())
            {
                ChkCtrl.Content = "⌃ Control";
                ChkAlt.Content = "⌘ Command";
                ChkShift.Content = "⇧ Shift";
            }

            ChkCtrl.IsChecked = shortcut.Ctrl;
            ChkAlt.IsChecked = shortcut.Alt;
            ChkShift.IsChecked = shortcut.Shift;
            TxtKey.Text = shortcut.Key;

            CmbModel.ItemsSource = Models.Select(m => DictationLanguages.ModelName(m.Language, m.Model)).ToList();
            var chosen = OfflineModels.Find(shortcut.Language, shortcut.Model);
            CmbModel.SelectedIndex = Math.Max(0, Models.FindIndex(m => m.Language == shortcut.Language && m.Model == chosen));
        }

        public event EventHandler Removed;

        public ModelShortcut Shortcut
        {
            get
            {
                var (language, model) = Models[Math.Max(0, CmbModel.SelectedIndex)];
                return new ModelShortcut
                {
                    Language = language, Model = model.Id, Key = TxtKey.Text?.Trim().ToUpperInvariant() ?? "",
                    Ctrl = ChkCtrl.IsChecked == true, Alt = ChkAlt.IsChecked == true, Shift = ChkShift.IsChecked == true
                };
            }
        }

        private void OnModelChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbModel.SelectedIndex < 0) return;
            var (language, model) = Models[CmbModel.SelectedIndex];
            ModelPanel.Show(language, model);
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e) => Removed?.Invoke(this, EventArgs.Empty);
    }
}
