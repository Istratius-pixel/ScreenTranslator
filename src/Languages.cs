using System;
using System.Collections.Generic;

namespace ScreenTranslator
{
    public sealed class TargetLanguage
    {
        public string Code;        // ISO-код (Google, MyMemory, OpenAI-промпт)
        public string Name;        // название по-русски
        public string EnglishName; // для промпта LLM
        public string Yandex;      // код Yandex Cloud
        public string DeepL;       // код DeepL
    }

    internal static class Languages
    {
        public static readonly TargetLanguage[] All =
        {
            new TargetLanguage { Code = "ru", Name = "Русский", EnglishName = "Russian", Yandex = "ru", DeepL = "RU" },
            new TargetLanguage { Code = "en", Name = "Английский", EnglishName = "English", Yandex = "en", DeepL = "EN" },
            new TargetLanguage { Code = "uk", Name = "Украинский", EnglishName = "Ukrainian", Yandex = "uk", DeepL = "UK" },
            new TargetLanguage { Code = "be", Name = "Белорусский", EnglishName = "Belarusian", Yandex = "be", DeepL = "" },
            new TargetLanguage { Code = "kk", Name = "Казахский", EnglishName = "Kazakh", Yandex = "kk", DeepL = "" },
            new TargetLanguage { Code = "de", Name = "Немецкий", EnglishName = "German", Yandex = "de", DeepL = "DE" },
            new TargetLanguage { Code = "fr", Name = "Французский", EnglishName = "French", Yandex = "fr", DeepL = "FR" },
            new TargetLanguage { Code = "es", Name = "Испанский", EnglishName = "Spanish", Yandex = "es", DeepL = "ES" },
            new TargetLanguage { Code = "it", Name = "Итальянский", EnglishName = "Italian", Yandex = "it", DeepL = "IT" },
            new TargetLanguage { Code = "pt", Name = "Португальский", EnglishName = "Portuguese", Yandex = "pt", DeepL = "PT" },
            new TargetLanguage { Code = "pl", Name = "Польский", EnglishName = "Polish", Yandex = "pl", DeepL = "PL" },
            new TargetLanguage { Code = "cs", Name = "Чешский", EnglishName = "Czech", Yandex = "cs", DeepL = "CS" },
            new TargetLanguage { Code = "sk", Name = "Словацкий", EnglishName = "Slovak", Yandex = "sk", DeepL = "" },
            new TargetLanguage { Code = "nl", Name = "Нидерландский", EnglishName = "Dutch", Yandex = "nl", DeepL = "NL" },
            new TargetLanguage { Code = "tr", Name = "Турецкий", EnglishName = "Turkish", Yandex = "tr", DeepL = "TR" },
            new TargetLanguage { Code = "el", Name = "Греческий", EnglishName = "Greek", Yandex = "el", DeepL = "EL" },
            new TargetLanguage { Code = "bg", Name = "Болгарский", EnglishName = "Bulgarian", Yandex = "bg", DeepL = "BG" },
            new TargetLanguage { Code = "sr", Name = "Сербский", EnglishName = "Serbian", Yandex = "sr", DeepL = "" },
            new TargetLanguage { Code = "hr", Name = "Хорватский", EnglishName = "Croatian", Yandex = "hr", DeepL = "" },
            new TargetLanguage { Code = "ro", Name = "Румынский", EnglishName = "Romanian", Yandex = "ro", DeepL = "RO" },
            new TargetLanguage { Code = "hu", Name = "Венгерский", EnglishName = "Hungarian", Yandex = "hu", DeepL = "HU" },
            new TargetLanguage { Code = "fi", Name = "Финский", EnglishName = "Finnish", Yandex = "fi", DeepL = "FI" },
            new TargetLanguage { Code = "sv", Name = "Шведский", EnglishName = "Swedish", Yandex = "sv", DeepL = "SV" },
            new TargetLanguage { Code = "da", Name = "Датский", EnglishName = "Danish", Yandex = "da", DeepL = "DA" },
            new TargetLanguage { Code = "nb", Name = "Норвежский", EnglishName = "Norwegian", Yandex = "no", DeepL = "NB" },
            new TargetLanguage { Code = "zh-CN", Name = "Китайский (упрощ.)", EnglishName = "Simplified Chinese", Yandex = "zh", DeepL = "ZH" },
            new TargetLanguage { Code = "zh-TW", Name = "Китайский (традиц.)", EnglishName = "Traditional Chinese", Yandex = "zh", DeepL = "ZH-HANT" },
            new TargetLanguage { Code = "ja", Name = "Японский", EnglishName = "Japanese", Yandex = "ja", DeepL = "JA" },
            new TargetLanguage { Code = "ko", Name = "Корейский", EnglishName = "Korean", Yandex = "ko", DeepL = "KO" },
            new TargetLanguage { Code = "ar", Name = "Арабский", EnglishName = "Arabic", Yandex = "ar", DeepL = "AR" },
            new TargetLanguage { Code = "he", Name = "Иврит", EnglishName = "Hebrew", Yandex = "he", DeepL = "HE" },
            new TargetLanguage { Code = "fa", Name = "Персидский", EnglishName = "Persian", Yandex = "fa", DeepL = "" },
            new TargetLanguage { Code = "hi", Name = "Хинди", EnglishName = "Hindi", Yandex = "hi", DeepL = "" },
            new TargetLanguage { Code = "vi", Name = "Вьетнамский", EnglishName = "Vietnamese", Yandex = "vi", DeepL = "" },
            new TargetLanguage { Code = "id", Name = "Индонезийский", EnglishName = "Indonesian", Yandex = "id", DeepL = "ID" },
            new TargetLanguage { Code = "ms", Name = "Малайский", EnglishName = "Malay", Yandex = "ms", DeepL = "" },
            new TargetLanguage { Code = "th", Name = "Тайский", EnglishName = "Thai", Yandex = "th", DeepL = "" },
            new TargetLanguage { Code = "az", Name = "Азербайджанский", EnglishName = "Azerbaijani", Yandex = "az", DeepL = "" },
            new TargetLanguage { Code = "hy", Name = "Армянский", EnglishName = "Armenian", Yandex = "hy", DeepL = "" },
            new TargetLanguage { Code = "ka", Name = "Грузинский", EnglishName = "Georgian", Yandex = "ka", DeepL = "" },
            new TargetLanguage { Code = "uz", Name = "Узбекский", EnglishName = "Uzbek", Yandex = "uz", DeepL = "" }
        };

        public static TargetLanguage Find(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            string c = code.ToLowerInvariant();
            foreach (TargetLanguage l in All)
            {
                if (l.Code.ToLowerInvariant() == c) return l;
            }
            // «zh» и подобные сокращения -> первый подходящий по двум буквам
            foreach (TargetLanguage l in All)
            {
                if (l.Code.Length >= 2 && l.Code.Substring(0, 2).ToLowerInvariant() == c) return l;
            }
            return null;
        }

        // Краткая подпись для шапки окна: "EN" -> "RU".
        public static string ShortName(TargetLanguage l)
        {
            if (l == null) return "??";
            if (l.Code == "zh-CN") return "ZH";
            if (l.Code == "zh-TW") return "ZH-TW";
            return l.Code.ToUpperInvariant();
        }

        public static string ScriptOf(string ocrTag)
        {
            if (string.IsNullOrEmpty(ocrTag)) return "Latin";
            string tag = ocrTag.ToLowerInvariant();
            string two = tag.Split('-')[0];
            switch (two)
            {
                case "ru": case "uk": case "bg": case "mk": case "kk": case "be": case "tt": case "ba":
                case "ky": case "uz": case "tg": case "mn": case "os": case "cv": case "sah": case "ce":
                    return tag.Contains("latn") ? "Latin" : "Cyrillic";
                case "sr": case "srb":
                    return tag.Contains("cyrl") ? "Cyrillic" : "Latin";
                case "zh":
                    return (tag.Contains("hant") || tag.Contains("-tw") || tag.Contains("-hk") || tag.Contains("-mo")) ? "ChineseTraditional" : "ChineseSimplified";
                case "ja": return "Japanese";
                case "ko": return "Korean";
                case "ar": case "fa": case "ur": case "ps": case "ug": case "sd": case "ckb": return "Arabic";
                case "he": case "yi": return "Hebrew";
                case "el": return "Greek";
                case "hi": case "mr": case "ne": case "sa": return "Devanagari";
                case "th": return "Thai";
                case "hy": return "Armenian";
                case "ka": return "Georgian";
                case "bn": return "Bengali";
                case "ta": return "Tamil";
                case "te": return "Telugu";
                case "kn": return "Kannada";
                case "ml": return "Malayalam";
                case "my": return "Myanmar";
                case "km": return "Khmer";
                case "lo": return "Lao";
                default: return "Latin";
            }
        }

        public static string ScriptOfChar(char c)
        {
            if (c < 0x0250) return "Latin"; // латиница, цифры, знаки
            if (c >= 0x0370 && c <= 0x03FF) return "Greek";
            if (c >= 0x0400 && c <= 0x04FF) return "Cyrillic";
            if (c >= 0x0500 && c <= 0x052F) return "Cyrillic";
            if (c >= 0x0530 && c <= 0x058F) return "Armenian";
            if (c >= 0x0590 && c <= 0x05FF) return "Hebrew";
            if (c >= 0x0600 && c <= 0x06FF) return "Arabic";
            if (c >= 0x0750 && c <= 0x077F) return "Arabic";
            if (c >= 0x0900 && c <= 0x097F) return "Devanagari";
            if (c >= 0x0E00 && c <= 0x0E7F) return "Thai";
            if (c >= 0x10A0 && c <= 0x10FF) return "Georgian";
            if (c >= 0x1100 && c <= 0x11FF) return "Korean";
            if (c >= 0x3040 && c <= 0x30FF) return "Japanese";
            if (c >= 0x4E00 && c <= 0x9FFF) return "Han";
            if (c >= 0xAC00 && c <= 0xD7AF) return "Korean";
            if (c >= 0xF900 && c <= 0xFAFF) return "Han";
            if (c >= 0xFF00 && c <= 0xFFEF) return "Latin";
            return "Other";
        }

        // Иероглифы считаются «своими» для всех китайских и японского движков, хангыль — только для корейского.
        public static bool IsNativeFor(string charScript, string engineScript)
        {
            if (charScript == engineScript) return true;
            if (charScript == "Han") return engineScript.StartsWith("Chinese") || engineScript == "Japanese";
            return false;
        }
    }
}
