using System;
using System.Collections.Generic;
using System.Linq;

namespace Cloudict.Speech.Offline
{
    /// <summary>One file of the offline recognizer: what it is called on disk, and the download it
    /// comes from.</summary>
    public sealed class OfflineModelFile
    {
        /// <param name="fileName">Its name on disk, unpacked.</param>
        /// <param name="downloadBytes">Size of the download.</param>
        /// <param name="sha256">SHA-256 of the download.</param>
        /// <param name="url">Where it is, when not among tinyasr's own models. Unpacked if it ends in .gz.</param>
        public OfflineModelFile(string fileName, long downloadBytes, string sha256, string url = null)
        {
            FileName = fileName;
            DownloadBytes = downloadBytes;
            Sha256 = sha256;
            Url = url ?? OfflineModels.Source + fileName + ".gz";
        }

        public string FileName { get; }

        public long DownloadBytes { get; }

        public string Sha256 { get; }

        public string Url { get; }

        public bool IsCompressed => Url.EndsWith(".gz", StringComparison.Ordinal);
    }

    /// <summary>A model as the user chooses it: what it is good at, for one dictation language.</summary>
    public sealed class OfflineModel
    {
        internal OfflineModel(string id, OfflineModelFile file)
        {
            Id = id;
            File = file;
        }

        /// <summary>Kept in the settings, so it names the purpose and not the file: a better model for
        /// the same purpose can take its place.</summary>
        public string Id { get; }

        public OfflineModelFile File { get; }

        /// <summary>Localization keys of its name and of a line on when to choose it.</summary>
        public string NameKey => $"Offline_Variant_{Id}";
        public string HintKey => $"Offline_Variant_{Id}_Hint";
    }

    /// <summary>
    /// The language models of tinyasr, the on-device recognizer Telegram's apps use, for the
    /// languages Cloudict offers as dictation languages. Persian has a choice of them.
    ///
    /// <para>Pinned to one commit of the project and verified by hash: the models and the engine
    /// built into <c>cloudict-asr</c> must match, and a download that was cut short or altered on
    /// the way must never be loaded.</para>
    /// </summary>
    public static class OfflineModels
    {
        public const string Source =
            "https://github.com/dkaraush/tinyasr/raw/fe093cb214523821999dc66caca0a5ba0d87c07e/models/";

        /// <summary>Silero voice-activity detection, needed by every language.</summary>
        public static readonly OfflineModelFile Vad = new("silero_vad.onnx", 1_936_861,
            "4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13");

        private static readonly OfflineModelFile EnRuUk = new("en-ru-uk.tzf", 33_400_935,
            "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53");

        private static readonly OfflineModelFile Persian = new("fa.tzf", 35_815_700,
            "aaec798b1752cac92070a21f76ade1eb5773d118990345006f92891978a81514");

        // Trained for Persian and English together. Where a word could be written either way it leans to
        // formal Persian ("را", "کنند"), at half the processing: on 22,000 read words it wrote a formal
        // word in its spoken form 10 times, against 18 for the one above.
        private static readonly OfflineModelFile PersianFormal = new("en-fa.tzf", 30_111_631,
            "026ec5da9f9eede7619f2c18e1fe2766a389dd6368f998572d2edc7cb9e36411");

        // Shenava Rizeh, a community fine-tune of the one above for everyday speech. Fewest errors on
        // podcast conversation: 13.8% of words, against 15.8% and 15.2%. Also half the processing.
        private static readonly OfflineModelFile PersianConversational = new("shenava-rizeh-v1.6.tzf", 34_619_127,
            "df181fd7664592c013d0b8346f41331be16c50ddc7ddea8c38bbc3abe9965fc1",
            "https://huggingface.co/Reza2kn/Shenava-Rizeh-v1.6/resolve/ba40e475ebb59484ef5ffbfdd7cb030848525e34/shenava-rizeh-v1.6.tzf");

        private static readonly OfflineModelFile Arabic = new("ar.tzf", 31_288_207,
            "5fe1ead077de58c3ad899b9ca8f25bf64797872ca8f8a380d41a8ed927e8cbb4");

        private static readonly OfflineModelFile FrDe = new("fr-de.tzf", 32_274_593,
            "bad824503ae2250abab9004e36e863746e540209e01200a2294314e185a6b226");

        private static readonly OfflineModelFile EnEsItPt = new("en-es-it-pt.tzf", 32_201_841,
            "7f2dcfcf16abd076769291aff538afa48ae08697c1ec69b90c7b9896f28b2e20");

        private static readonly OfflineModelFile TrAz = new("tr-az.tzf", 31_313_514,
            "84120b4649fa4d0d44888ef149d03cac9e4cdfd895d3dd17739f07cc63c85f67");

        private static readonly OfflineModelFile Nordic = new("nl-sv-no-da-is-af.tzf", 38_278_216,
            "f3953e13b986071c11fc333ae6d9ca973fc0a67e9364fb5203e4ac7082e8d234");

        private static readonly OfflineModelFile PlCsSk = new("pl-cs-sk.tzf", 31_813_790,
            "571550b959e5214de3d8426db75cf108eda63bb532795200c32f0838fbb91849");

        private static readonly OfflineModelFile HiMrUr = new("hi-mr-ur.tzf", 31_845_599,
            "5f537351717b1770462a9d5b5c073e02a8f861b7610afcf517f7b7127cff3840");

        private static readonly OfflineModelFile Chinese = new("zh.tzf", 37_248_441,
            "5c381dab6ed388ac485c957835e3fe0d67edaebf00c98163b0666dabab478eea");

        private static readonly OfflineModelFile Japanese = new("ja.tzf", 38_764_152,
            "a45ae9ceefd835f445129186d305162ee40a2c7603b2c8bd762e4a51cbb303d7");

        private static readonly OfflineModelFile Korean = new("ko.tzf", 37_771_646,
            "90628502ceb88b0d06f7d47a0d01f2a2c5be7ff5df940050c8a58837396a24f0");

        public const string Standard = "Standard";
        public const string Formal = "Formal";
        public const string Conversational = "Conversational";

        private static OfflineModel[] Only(OfflineModelFile file) => new[] { new OfflineModel(Standard, file) };

        private static readonly Dictionary<string, OfflineModel[]> ByLanguage =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = Only(EnRuUk), ["ru"] = Only(EnRuUk), ["uk"] = Only(EnRuUk),
                ["fa"] = new[]
                {
                    new OfflineModel(Standard, Persian),
                    new OfflineModel(Formal, PersianFormal),
                    new OfflineModel(Conversational, PersianConversational)
                },
                ["ar"] = Only(Arabic),
                ["fr"] = Only(FrDe), ["de"] = Only(FrDe),
                ["es"] = Only(EnEsItPt), ["it"] = Only(EnEsItPt), ["pt"] = Only(EnEsItPt),
                ["tr"] = Only(TrAz),
                ["nl"] = Only(Nordic), ["sv"] = Only(Nordic),
                ["pl"] = Only(PlCsSk),
                ["hi"] = Only(HiMrUr),
                ["zh"] = Only(Chinese),
                ["ja"] = Only(Japanese),
                ["ko"] = Only(Korean),
            };

        /// <summary>The base language of a dictation code: "fa" for "fa-IR".</summary>
        public static string BaseLanguage(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return "en";
            var separator = code.IndexOfAny(new[] { '-', '_' });
            return (separator < 0 ? code : code[..separator]).Trim().ToLowerInvariant();
        }

        /// <summary>The models for a dictation language, the usual one first. Empty when there is none.</summary>
        public static IReadOnlyList<OfflineModel> For(string code) =>
            ByLanguage.TryGetValue(BaseLanguage(code), out var models) ? models : Array.Empty<OfflineModel>();

        /// <summary>A language's model by its id; the usual one when the id is not one of its own. Null
        /// when the language has no model.</summary>
        public static OfflineModel Find(string code, string id)
        {
            var models = For(code);
            return models.FirstOrDefault(m => m.Id == id) ?? models.FirstOrDefault();
        }

        /// <summary>The model the settings call for: the chosen one of the dictation language.</summary>
        public static OfflineModel Active(AppSettings settings) =>
            Find(settings?.TypingLanguage, settings?.OfflineModelIdFor(settings.TypingLanguage));
    }
}
