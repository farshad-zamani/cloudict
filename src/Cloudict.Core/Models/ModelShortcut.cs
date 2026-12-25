using System.Collections.Generic;
using System.Linq;
using Cloudict.Abstractions;

namespace Cloudict
{
    /// <summary>A global shortcut that switches dictation to one language's offline model.</summary>
    public sealed class ModelShortcut
    {
        public string Language { get; set; } = "en";

        /// <summary>The model's id within the language (see <see cref="Speech.Offline.OfflineModels"/>).</summary>
        public string Model { get; set; } = Speech.Offline.OfflineModels.Standard;

        public string Key { get; set; } = "";
        public bool Ctrl { get; set; } = true;
        public bool Shift { get; set; }

        /// <summary>Alt; on a Mac, Command, like the other shortcuts.</summary>
        public bool Alt { get; set; } = true;

        /// <summary>
        /// The first shortcut of these settings that repeats an earlier one or has no usable key, as
        /// its position in <see cref="AppSettings.ModelShortcuts"/>; -1 when all are fine. Two actions
        /// on one key would leave one of them silently dead.
        /// </summary>
        public static int FirstProblem(AppSettings settings)
        {
            var taken = new HashSet<(InjectedKey, bool, bool, bool)>
            {
                (KeyNames.Parse(settings.ShortcutKey), settings.ShortcutCtrl, settings.ShortcutShift, settings.ShortcutAlt),
                (KeyNames.Parse(settings.StopShortcutKey), settings.StopShortcutCtrl, settings.StopShortcutShift, settings.StopShortcutAlt)
            };

            var shortcuts = settings.ModelShortcuts ?? new List<ModelShortcut>();
            return shortcuts.FindIndex(s =>
            {
                var key = KeyNames.Parse(s.Key);
                // A bare key, or one with only Shift, would be taken from every other program.
                return key == InjectedKey.None || (!s.Ctrl && !s.Alt) || !taken.Add((key, s.Ctrl, s.Shift, s.Alt));
            });
        }

        /// <summary>The first of Ctrl+Alt+1 to 9 that no shortcut uses, or an empty key.</summary>
        public static string FreeKey(IEnumerable<ModelShortcut> shortcuts)
        {
            var used = shortcuts.Select(s => s.Key?.Trim()).ToHashSet();
            return Enumerable.Range(1, 9).Select(n => n.ToString()).FirstOrDefault(n => !used.Contains(n)) ?? "";
        }
    }
}
