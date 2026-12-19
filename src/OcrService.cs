using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ScreenTranslator
{
    public sealed class OcrWordData
    {
        public string Text = string.Empty;
        public Rectangle Bounds;
    }

    public sealed class OcrLineData
    {
        public string Text = string.Empty;
        public Rectangle Bounds;
        public List<OcrWordData> Words = new List<OcrWordData>();
    }

    public sealed class OcrText
    {
        public string Text = string.Empty;
        public string LanguageTag = string.Empty;
        public bool NoSpaces;   // китайский/японский: слова склеиваются без пробелов
        public List<OcrLineData> Lines = new List<OcrLineData>();

        public string LineText(int line)
        {
            return line >= 0 && line < Lines.Count ? Lines[line].Text : string.Empty;
        }
    }

    // Распознавание через встроенный в Windows 10/11 движок Windows.Media.Ocr.
    // В режиме «авто» картинка прогоняется через движки разных алфавитов (латиница, кириллица, иероглифы…)
    // и выбирается результат с наибольшей долей «родных» для движка букв.
    internal static class OcrService
    {
        private const string Auto = "auto";
        private static string[] _languages;
        private static DateTime _languagesAt = DateTime.MinValue;

        private static readonly HashSet<string> CommonEn = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "to", "of", "in", "is", "for", "on", "with", "you", "that", "this", "from", "are", "or", "be",
            "by", "as", "at", "it", "not", "your", "all", "can", "file", "files", "open", "save", "settings", "download",
            "cancel", "ok", "yes", "no", "search", "error", "name", "size", "type", "date", "view", "edit", "help",
            "options", "delete", "copy", "paste", "new", "add", "close", "next", "back", "exit", "click", "select",
            "user", "account", "password", "email", "home", "page", "more", "now", "playing", "was", "were",
            "have", "has", "will", "which", "their", "when", "what", "about", "there", "they", "his", "her", "she"
        };

        private static readonly HashSet<string> CommonRu = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "и", "в", "не", "на", "что", "с", "это", "как", "по", "но", "из", "у", "за", "то", "же", "от", "для",
            "был", "она", "они", "мы", "вы", "он", "я", "а", "да", "ее", "его", "их", "при", "или", "под", "чтобы",
            "файл", "файла", "открыть", "сохранить", "настройки", "скачать", "отмена", "ошибка", "имя", "размер",
            "тип", "дата", "вид", "правка", "справка", "параметры", "удалить", "копировать", "вставить", "создать",
            "добавить", "закрыть", "далее", "назад", "выход", "выбрать", "пользователь", "пароль", "почта", "страница",
            "сейчас", "играет", "очередь", "текст", "песни", "громкость", "здесь", "окно", "экран", "переводчик"
        };

        private const string NeutralSymbols = "$€£¥©®™°±×·•…→←↑↓‹›«»€‚„“”‘’–—";

        public static string[] AvailableLanguages()
        {
            if (_languages != null && (DateTime.UtcNow - _languagesAt).TotalSeconds < 30) return _languages;
            try
            {
                var list = new List<string>();
                foreach (Language l in OcrEngine.AvailableRecognizerLanguages) list.Add(l.LanguageTag);
                _languages = list.ToArray();
            }
            catch (Exception ex)
            {
                Log.Error("OcrService.AvailableLanguages", ex);
                if (_languages == null) _languages = new string[0];
            }
            _languagesAt = DateTime.UtcNow;
            return _languages;
        }

        // scale — во сколько раз изображение увеличено перед распознаванием; координаты слов возвращаются в пикселях оригинала.
        // keep — прямоугольник выделения в координатах изображения; слова вне него отбрасываются.
        public static async Task<OcrText> RecognizeAsync(Bitmap image, string requestedTag, int scale, Rectangle? keep)
        {
            List<string> candidates = Candidates(requestedTag);
            if (candidates.Count == 0)
            {
                throw new InvalidOperationException(requestedTag == Auto
                    ? "В Windows не установлен ни один язык распознавания. Добавьте язык в Параметрах Windows."
                    : "Язык распознавания \"" + requestedTag + "\" не установлен в Windows.");
            }
            if (scale < 1) scale = 1;

            byte[] pixels = ToBgra(image);
            var buffer = WindowsRuntimeBufferExtensions.AsBuffer(pixels, 0, pixels.Length);
            OcrText best = null;
            double bestScore = double.NegativeInfinity;
            bool bestStrong = false;
            var results = new List<OcrText>();

            foreach (string tag in candidates)
            {
                OcrText item;
                try
                {
                    OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Language(tag));
                    if (engine == null) continue;
                    using (SoftwareBitmap bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                        buffer, BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore))
                    {
                        OcrResult result = await engine.RecognizeAsync(bitmap).AsTask();
                        item = Build(result, tag, scale);
                        if (keep.HasValue) Clip(item, keep.Value);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("OCR " + tag, ex);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(item.Text)) continue;
                if (requestedTag != Auto) return item;
                results.Add(item);

                double score;
                bool strong;
                Score(item.Text, tag, out score, out strong);
                Log.Write(string.Format("OCR {0}: score={1:F1} strong={2} text={3}", tag, score, strong, Preview(item.Text)));
                if ((strong && !bestStrong) || (strong == bestStrong && score > bestScore))
                {
                    best = item;
                    bestScore = score;
                    bestStrong = strong;
                }
            }
            return best == null ? null : MergeForeignLines(best, results);
        }

        // В смешанном тексте (русский интерфейс с английскими строками и наоборот) каждый движок читает «чужие» строки
        // с ошибками, причём латиница у нелатинского движка остаётся латиницей, а вот английский движок кириллицу
        // превращает в латинские двойники. Поэтому строка берётся у того движка, который прочёл её буквами своего алфавита,
        // а претензия нелатинского движка весит больше латинской. Смешанные строки (в одной строке два алфавита) не трогаем.
        private static OcrText MergeForeignLines(OcrText best, List<OcrText> results)
        {
            string own = Languages.ScriptOf(best.LanguageTag);
            bool changed = false;
            var merged = new OcrText { LanguageTag = best.LanguageTag, NoSpaces = best.NoSpaces };
            foreach (OcrLineData line in best.Lines)
            {
                OcrLineData replacement = null;
                int letters;
                string script = PureScript(line.Text, out letters);
                // кандидаты на замену: строки, прочитанные латиницей, и строки почти без букв (знаки вместо текста)
                bool eligible = script == null ? letters < 3 : script == "Latin" || !Languages.IsNativeFor(script, own);
                if (eligible)
                {
                    OcrLineData latin = null;
                    foreach (OcrText other in results)
                    {
                        if (other == best) continue;
                        OcrLineData candidate = ForeignLine(best, other, line);
                        if (candidate == null || !IsNativeReading(candidate.Text, other.LanguageTag)) continue;
                        if (Languages.ScriptOf(other.LanguageTag) == "Latin") { if (latin == null) latin = candidate; }
                        else { replacement = candidate; break; }
                    }
                    if (replacement == null && own != "Latin") replacement = latin;
                }
                if (replacement == null) replacement = line; else changed = true;
                AddLine(merged, replacement);
            }
            if (!changed) return best;
            SetText(merged);
            return merged;
        }

        // Строка прочитана буквами «своего» для движка алфавита.
        private static bool IsNativeReading(string text, string tag)
        {
            int letters;
            string script = PureScript(text, out letters);
            return script != null && Languages.IsNativeFor(script, Languages.ScriptOf(tag));
        }

        // Алфавит строки, если в ней не меньше трёх букв и они почти все (не меньше 90%) из одного алфавита, иначе null.
        // Запас нужен из-за случайных значков: галочку перед строкой движок может прочитать как букву.
        private static string PureScript(string text, out int letters)
        {
            var counts = new Dictionary<string, int>();
            letters = 0;
            foreach (char c in text)
            {
                if (!char.IsLetter(c)) continue;
                string script = Languages.ScriptOfChar(c);
                int count;
                counts.TryGetValue(script, out count);
                counts[script] = count + 1;
                letters++;
            }
            foreach (KeyValuePair<string, int> pair in counts)
                if (pair.Value >= 3 && pair.Value * 10 >= letters * 9) return pair.Key;
            return null;
        }

        // Строка другого движка на том же месте — только если строки двух движков соотносятся один к одному:
        // иначе чужая строка может накрыть соседние или, наоборот, оказаться обрывком.
        private static OcrLineData ForeignLine(OcrText best, OcrText other, OcrLineData line)
        {
            OcrLineData match = null;
            foreach (OcrLineData candidate in other.Lines)
            {
                if (!SameRow(line.Bounds, candidate.Bounds)) continue;
                if (match != null) return null;
                match = candidate;
            }
            if (match == null) return null;
            foreach (OcrLineData sibling in best.Lines)
                if (sibling != line && SameRow(sibling.Bounds, match.Bounds)) return null;
            var copy = new OcrLineData();
            var text = new StringBuilder();
            foreach (OcrWordData word in match.Words)
            {
                copy.Words.Add(new OcrWordData { Text = word.Text, Bounds = word.Bounds });
                if (text.Length > 0) text.Append(' ');
                text.Append(word.Text);
            }
            copy.Text = text.ToString();
            return copy.Words.Count > 0 ? copy : null;
        }

        // Одна и та же строка текста: полосы по вертикали перекрываются больше чем наполовину и пересекаются по горизонтали.
        private static bool SameRow(Rectangle a, Rectangle b)
        {
            int overlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            int height = Math.Min(a.Height, b.Height);
            return height > 0 && overlap * 2 >= height && a.Left < b.Right && b.Left < a.Right;
        }

        private static string Preview(string text)
        {
            string one = text.Replace("\r", " ").Replace("\n", " ");
            return one.Length > 80 ? one.Substring(0, 80) + "…" : one;
        }

        private static OcrText Build(OcrResult result, string tag, int scale)
        {
            bool noSpaces = tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
            var item = new OcrText { LanguageTag = tag, NoSpaces = noSpaces };
            foreach (OcrLine line in result.Lines)
            {
                var data = new OcrLineData();
                foreach (OcrWord word in line.Words)
                {
                    var bounds = ScaleRect(word.BoundingRect, scale);
                    if (bounds.Width < 1 || bounds.Height < 1) continue;
                    data.Words.Add(new OcrWordData { Text = word.Text, Bounds = bounds });
                }
                if (!WorthKeeping(data, noSpaces)) continue;
                AddLine(item, data);
            }
            SetText(item);
            return item;
        }

        // Значки и иконки движок иногда принимает за текст: строки без букв и цифр («|», «—», «:•») и одиночные буквы
        // («o», «x» — кнопки и маркеры) отбрасываем. Для языков без пробелов (китайский, японский) один знак — нормальный текст.
        private static bool WorthKeeping(OcrLineData line, bool noSpaces)
        {
            if (line.Words.Count == 0) return false;
            string text = line.Words[0].Text;
            bool alphanumeric = false;
            foreach (char c in text)
                if (char.IsLetterOrDigit(c)) { alphanumeric = true; break; }
            if (!alphanumeric) return false;
            if (noSpaces) return true;
            return !(line.Words.Count == 1 && text.Length <= 1 && !char.IsDigit(text[0]));
        }

        // Поля вокруг выделения нужны движку, чтобы прочитать разрезанные краем слова целиком;
        // в результат попадают только слова, хотя бы наполовину лежащие внутри рамки.
        private static void Clip(OcrText item, Rectangle keep)
        {
            var lines = item.Lines;
            item.Lines = new List<OcrLineData>();
            foreach (OcrLineData line in lines)
            {
                var kept = new List<OcrWordData>();
                foreach (OcrWordData word in line.Words)
                {
                    Rectangle inside = Rectangle.Intersect(word.Bounds, keep);
                    if (inside.IsEmpty) continue;
                    if ((long)inside.Width * inside.Height * 2 < (long)word.Bounds.Width * word.Bounds.Height) continue;
                    // координаты приводятся к левому верхнему углу выделения — как будто полей не было
                    word.Bounds = new Rectangle(inside.X - keep.X, inside.Y - keep.Y, inside.Width, inside.Height);
                    kept.Add(word);
                }
                line.Words = kept;
                AddLine(item, line);
            }
            SetText(item);
        }

        private static void SetText(OcrText item)
        {
            var all = new StringBuilder();
            foreach (OcrLineData line in item.Lines)
            {
                if (all.Length > 0) all.Append('\n');
                all.Append(line.Text);
            }
            item.Text = all.ToString();
        }

        // Сводит строку по её словам: текст и общий прямоугольник. Пустые строки не добавляются.
        private static void AddLine(OcrText item, OcrLineData line)
        {
            if (line.Words.Count == 0) return;
            var text = new StringBuilder();
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (OcrWordData word in line.Words)
            {
                if (!item.NoSpaces && text.Length > 0) text.Append(' ');
                text.Append(word.Text);
                left = Math.Min(left, word.Bounds.Left);
                top = Math.Min(top, word.Bounds.Top);
                right = Math.Max(right, word.Bounds.Right);
                bottom = Math.Max(bottom, word.Bounds.Bottom);
            }
            line.Text = text.ToString();
            line.Bounds = Rectangle.FromLTRB(left, top, right, bottom);
            item.Lines.Add(line);
        }

        private static Rectangle ScaleRect(Windows.Foundation.Rect rect, int scale)
        {
            return new Rectangle(
                (int)Math.Round(rect.X / scale), (int)Math.Round(rect.Y / scale),
                Math.Max(1, (int)Math.Round(rect.Width / scale)), Math.Max(1, (int)Math.Round(rect.Height / scale)));
        }

        // Какие движки запускать: либо один заданный, либо по одному представителю на алфавит.
        private static List<string> Candidates(string requestedTag)
        {
            var available = new List<string>(AvailableLanguages());
            if (requestedTag != Auto && !string.IsNullOrEmpty(requestedTag))
            {
                string exact = available.Find(t => string.Equals(t, requestedTag, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return new List<string> { exact };
                string two = requestedTag.Split('-')[0].ToLowerInvariant();
                string loose = available.Find(t => t.Split('-')[0].ToLowerInvariant() == two);
                return loose != null ? new List<string> { loose } : new List<string>();
            }

            string[] priority =
            {
                "en-US", "en-GB", "en", "ru", "de", "fr", "es", "it", "pt-BR", "pt", "pl", "nl", "tr", "uk",
                "zh-Hans-CN", "zh-Hans", "zh-Hant-TW", "zh-Hant", "zh-TW", "ja", "ko", "ar", "he", "el"
            };
            available.Sort((a, b) => Rank(a, priority).CompareTo(Rank(b, priority)));

            var result = new List<string>();
            var seenScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string tag in available)
            {
                string script = Languages.ScriptOf(tag);
                bool singlePerScript = script != "ChineseSimplified" && script != "ChineseTraditional" && script != "Japanese" && script != "Korean";
                if (singlePerScript && !seenScripts.Add(script)) continue;
                result.Add(tag);
                if (result.Count >= 8) break;
            }
            return result;
        }

        private static int Rank(string tag, string[] priority)
        {
            for (int i = 0; i < priority.Length; i++)
            {
                if (string.Equals(tag, priority[i], StringComparison.OrdinalIgnoreCase)) return i;
            }
            return priority.Length;
        }

        // strong = результат состоит в основном из букв «своего» нелатинского алфавита — это почти наверняка он и есть,
        // потому что латиницу узнают все движки, а, например, кириллицу — только кириллический.
        private static void Score(string text, string tag, out double score, out bool strong)
        {
            string script = Languages.ScriptOf(tag);
            int native = 0, other = 0, digits = 0, bad = 0;
            foreach (char c in text)
            {
                if (char.IsLetter(c))
                {
                    if (Languages.IsNativeFor(Languages.ScriptOfChar(c), script)) native++;
                    else other++;
                }
                else if (char.IsDigit(c)) digits++;
                else if (char.IsWhiteSpace(c)) { }
                else if (char.IsPunctuation(c) || NeutralSymbols.IndexOf(c) >= 0) { }
                else bad++;
            }
            int letters = native + other;
            strong = script != "Latin" && native >= 2 && native >= 0.6 * letters;
            double common = CommonWordHits(text, tag);
            score = native + 0.15 * other + 0.3 * digits - 3.0 * bad + 2.0 * common;
        }

        private static int CommonWordHits(string text, string tag)
        {
            HashSet<string> set = null;
            if (tag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) set = CommonEn;
            else if (tag.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) set = CommonRu;
            if (set == null) return 0;
            int hits = 0;
            foreach (string part in text.Split(Delimiters(), StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Length > 1 && set.Contains(part)) hits++;
            }
            return hits;
        }

        private static char[] Delimiters()
        {
            return " \t\r\n.,;:!?()[]{}<>\"'«»„“”/\\|+-_*=&%#@~^".ToCharArray();
        }

        private static byte[] ToBgra(Bitmap bmp)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[bmp.Width * bmp.Height * 4];
                for (int y = 0; y < bmp.Height; y++)
                {
                    long source = data.Scan0.ToInt64() + y * data.Stride;
                    Marshal.Copy(new IntPtr(source), bytes, y * bmp.Width * 4, bmp.Width * 4);
                }
                return bytes;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }
}
