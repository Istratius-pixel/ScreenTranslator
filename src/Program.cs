using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenTranslator
{
    internal static class Program
    {
        public const string AppName = "Экранный переводчик";
        private const string MutexName = @"Local\ScreenTranslator.Singleton";

        [STAThread]
        private static int Main(string[] args)
        {
            Native.SetProcessDpiAwarenessContext(Native.DpiPerMonitorV2);

            // Служебные команды (--shot, --ocr, --translate, --langs) работают без трея, в отдельном MTA-потоке.
            if (args.Length > 0 && IsUtility(args[0]))
            {
                int code = 1;
                var thread = new Thread(delegate() { code = RunUtility(args); });
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                thread.Join();
                return code;
            }

            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    Signal(args);
                    return 0;
                }
                if (args.Length > 0 && args[0] == "--exit") return 0; // останавливать нечего
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new AppContext(args))
                {
                    Application.Run(app);
                }
            }
            return 0;
        }

        private static bool IsUtility(string command)
        {
            return command == "--shot" || command == "--ocr" || command == "--translate" || command == "--langs" || command == "--help";
        }

        // Вторая копия процесса лишь передаёт команду уже запущенной и завершается.
        private static void Signal(string[] args)
        {
            string command = args.Length > 0 ? args[0] : null;
            try
            {
                if (command == "--capture")
                {
                    Native.PostMessage(Native.HWND_BROADCAST, (int)Native.RegisterWindowMessage("ScreenTranslator.Capture"), IntPtr.Zero, IntPtr.Zero);
                }
                else if (command == "--settings")
                {
                    Native.PostMessage(Native.HWND_BROADCAST, (int)Native.RegisterWindowMessage("ScreenTranslator.Settings"), IntPtr.Zero, IntPtr.Zero);
                }
                else if (command == "--exit")
                {
                    Native.PostMessage(Native.HWND_BROADCAST, (int)Native.RegisterWindowMessage("ScreenTranslator.Exit"), IntPtr.Zero, IntPtr.Zero);
                }
                else if (command == "--ui-test" && args.Length > 1)
                {
                    string[] p = args[1].Split(',');
                    int x, y, w, h;
                    if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                    {
                        var wParam = new IntPtr((long)((x & 0xFFFF) << 16 | (y & 0xFFFF)));
                        var lParam = new IntPtr((long)((w & 0xFFFF) << 16 | (h & 0xFFFF)));
                        Native.PostMessage(Native.HWND_BROADCAST, (int)Native.RegisterWindowMessage("ScreenTranslator.Region"), wParam, lParam);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("signal", ex);
            }
        }

        private static int RunUtility(string[] a)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            string outFile = Option(a, "--out");
            try
            {
                switch (a[0])
                {
                    case "--help":
                        Emit("ScreenTranslator.exe — экранный переводчик\n" +
                             "  (без аргументов)        запустить в фоне (трей)\n" +
                             "  --capture               начать выделение области\n" +
                             "  --settings              открыть настройки\n" +
                             "  --exit                  закрыть приложение\n" +
                             "  --shot <out.png>        снимок экрана в файл\n" +
                             "  --ocr <image> [--lang xx] [--out f]   распознать текст на картинке\n" +
                             "  --translate <текст> [--to ru] [--provider p] [--out f]\n" +
                             "  --langs                 список OCR-языков Windows", outFile);
                        return 0;
                    case "--langs":
                        {
                            var sb = new StringBuilder();
                            foreach (string tag in OcrService.AvailableLanguages()) sb.AppendLine(tag);
                            Emit(sb.ToString().TrimEnd(), outFile);
                            return 0;
                        }
                    case "--shot":
                        using (var bmp = Capture.VirtualScreen())
                        {
                            string path = Path.GetFullPath(a[1]);
                            bmp.Save(path, ImageFormat.Png);
                            Emit("saved " + path, outFile);
                        }
                        return 0;
                    case "--ocr":
                        {
                            string lang = Option(a, "--lang") ?? "auto";
                            using (var source = new Bitmap(Path.GetFullPath(a[1])))
                            {
                                int scale;
                                using (var region = Capture.CropForOcr(source, new Rectangle(0, 0, source.Width, source.Height), out scale))
                                {
                                    var watch = System.Diagnostics.Stopwatch.StartNew();
                                    OcrText text = Task.Run(() => OcrService.RecognizeAsync(region, lang, scale, null)).GetAwaiter().GetResult();
                                    Emit(string.Format("engine={0} time={1} ms size={2}x{3}", text == null ? "-" : text.LanguageTag, watch.ElapsedMilliseconds, region.Width, region.Height), outFile);
                                    Emit(text == null ? "(текст не найден)" : text.Text, outFile);
                                }
                            }
                            return 0;
                        }
                    case "--translate":
                        {
                            Settings s = Settings.Load();
                            string provider = Option(a, "--provider");
                            if (provider != null) s.Provider = provider;
                            TargetLanguage target = Languages.Find(Option(a, "--to") ?? "ru");
                            var watch = System.Diagnostics.Stopwatch.StartNew();
                            TranslationResult r = Translator.TranslateAsync(a[1], target, s, CancellationToken.None).GetAwaiter().GetResult();
                            Emit(string.Format("provider={0} detected={1} time={2} ms", r.Provider, r.DetectedLanguage, watch.ElapsedMilliseconds), outFile);
                            Emit(r.Text, outFile);
                            return 0;
                        }
                    default:
                        Emit("Неизвестная команда: " + a[0], outFile);
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Emit("ОШИБКА: " + ex.Message, outFile);
                return 1;
            }
        }

        private static string Option(string[] a, string name)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        // У GUI-приложения нет настоящей консоли, поэтому пишем в stdout напрямую в UTF-8.
        private static void Emit(string text, string outFile)
        {
            try
            {
                using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
                {
                    writer.WriteLine(text);
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(outFile))
            {
                try { File.AppendAllText(Path.GetFullPath(outFile), text + Environment.NewLine, Encoding.UTF8); } catch { }
            }
        }
    }
}
