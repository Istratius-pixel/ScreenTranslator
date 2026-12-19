using System;
using System.IO;
using System.Text;

namespace ScreenTranslator
{
    // Лог в %APPDATA%\ScreenTranslator\log.txt — для диагностики на машине пользователя.
    internal static class Log
    {
        private static readonly object Sync = new object();

        private static string FilePath
        {
            get { return Path.Combine(Settings.AppDir, "log.txt"); }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(Settings.AppDir);
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 262144) File.WriteAllText(FilePath, string.Empty, Encoding.UTF8);
                    File.AppendAllText(FilePath, DateTime.Now.ToString("dd.MM HH:mm:ss.fff ") + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // лог не должен ронять приложение
            }
        }

        public static void Error(string where, Exception ex)
        {
            Write("ERROR " + where + ": " + ex);
        }
    }
}
