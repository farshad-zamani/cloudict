using System;
using System.Collections.Generic;

namespace Cloudict.Speech.Offline
{
    /// <summary>One file of the offline recognizer: what it is called once unpacked, and the
    /// compressed download it comes from.</summary>
    public sealed class OfflineModelFile
    {
        public OfflineModelFile(string fileName, long downloadBytes, string sha256)
        {
            FileName = fileName;
            DownloadBytes = downloadBytes;
            Sha256 = sha256;
        }

        public string FileName { get; }

        /// <summary>Size of the gzip download.</summary>
        public long DownloadBytes { get; }

        /// <summary>SHA-256 of the gzip download.</summary>
        public string Sha256 { get; }

        public string DownloadName => FileName + ".gz";
    }

    /// <summary>
    /// The language models of tinyasr, the on-device recognizer Telegram's apps use, for the
    /// languages Cloudict offers as dictation languages.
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

        private static readonly Dictionary<string, OfflineModelFile> ByLanguage =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = EnRuUk, ["ru"] = EnRuUk, ["uk"] = EnRuUk,
                ["fa"] = Persian,
                ["ar"] = Arabic,
                ["fr"] = FrDe, ["de"] = FrDe,
                ["es"] = EnEsItPt, ["it"] = EnEsItPt, ["pt"] = EnEsItPt,
                ["tr"] = TrAz,
                ["nl"] = Nordic, ["sv"] = Nordic,
                ["pl"] = PlCsSk,
                ["hi"] = HiMrUr,
                ["zh"] = Chinese,
                ["ja"] = Japanese,
                ["ko"] = Korean,
            };

        /// <summary>The base language of a dictation code: "fa" for "fa-IR".</summary>
        public static string BaseLanguage(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return "en";
            var separator = code.IndexOfAny(new[] { '-', '_' });
            return (separator < 0 ? code : code[..separator]).Trim().ToLowerInvariant();
        }

        /// <summary>The model for a dictation language, or null when there is none.</summary>
        public static OfflineModelFile ForLanguage(string code) =>
            ByLanguage.TryGetValue(BaseLanguage(code), out var model) ? model : null;
    }
}
