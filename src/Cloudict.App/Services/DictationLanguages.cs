using System.Linq;
using Cloudict.Speech.Offline;

namespace Cloudict.App.Services
{
    /// <summary>The languages Cloudict offers to dictate in, shown in their own script so they are
    /// recognizable.</summary>
    internal static class DictationLanguages
    {
        public static readonly (string Code, string Label)[] All =
        {
            ("en", "English"), ("fa", "فارسی — Persian"), ("ar", "العربية — Arabic"),
            ("fr", "Français — French"), ("de", "Deutsch — German"), ("es", "Español — Spanish"),
            ("it", "Italiano — Italian"), ("pt", "Português — Portuguese"), ("ru", "Русский — Russian"),
            ("tr", "Türkçe — Turkish"), ("nl", "Nederlands — Dutch"), ("pl", "Polski — Polish"),
            ("uk", "Українська — Ukrainian"), ("sv", "Svenska — Swedish"), ("hi", "हिन्दी — Hindi"),
            ("zh", "中文 — Chinese"), ("ja", "日本語 — Japanese"), ("ko", "한국어 — Korean"),
        };

        /// <summary>The language's own name, for use inside a sentence.</summary>
        public static string Name(string code) =>
            All.FirstOrDefault(l => l.Code == code).Label?.Split(" — ")[0] ?? code;

        /// <summary>A model's name: its language, and what it is for where the language has several.</summary>
        public static string ModelName(string language, OfflineModel model) =>
            model == null || OfflineModels.For(language).Count < 2
                ? Name(language)
                : $"{Name(language)} — {Loc.Get(model.NameKey)}";
    }
}
