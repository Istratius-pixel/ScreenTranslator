using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ScreenTranslator
{
    internal static class Capture
    {
        private static Rectangle ToShot(Rectangle screenRect, Bitmap shot)
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            var r = new Rectangle(screenRect.X - vs.Left, screenRect.Y - vs.Top, screenRect.Width, screenRect.Height);
            r.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            return r.Width < 1 || r.Height < 1 ? new Rectangle(0, 0, 1, 1) : r;
        }

        // Снимок всего виртуального экрана (все мониторы), в физических пикселях.
        public static Bitmap VirtualScreen()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            var bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.Left, vs.Top, 0, 0, bmp.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        // Вырезает область 1:1 — её покажем «стеклом» на месте выделения.
        public static Bitmap Crop(Bitmap shot, Rectangle screenRect)
        {
            return shot.Clone(ToShot(screenRect, shot), PixelFormat.Format32bppRgb);
        }

        // Область для распознавания шире выделения на поля: движок читает слова целиком, даже если край рамки
        // разрезает их. Слова за пределами рамки потом отбрасываются.
        public static Rectangle OcrRegion(Rectangle screenRect)
        {
            int margin = (int)Math.Round(64 * DpiScale);
            Rectangle vs = SystemInformation.VirtualScreen;
            var r = new Rectangle(screenRect.X - margin, screenRect.Y - margin, screenRect.Width + 2 * margin, screenRect.Height + 2 * margin);
            r.Intersect(vs);
            return r;
        }

        // Вырезает область и увеличивает её: в масштабе 1:1 Windows OCR читает обычный интерфейсный текст с ошибками.
        public static Bitmap CropForOcr(Bitmap shot, Rectangle screenRect, out int scale)
        {
            Rectangle r = ToShot(screenRect, shot);
            scale = ScaleFor(r.Width, r.Height);
            var result = new Bitmap(r.Width * scale, r.Height * scale, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(result))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(shot, new Rectangle(0, 0, result.Width, result.Height), r, GraphicsUnit.Pixel);
            }
            return result;
        }

        private const int MaxScale = 4;
        private const long SoftPixels = 12000000;   // бюджет для увеличения 3–4x
        private const long HardPixels = 36000000;   // бюджет для 2x; крупнее — только если картинка не влезает совсем
        private const int MaxDimension = 8000;      // OcrEngine accepts at most 10000 px per side

        // Увеличение — максимально возможное (до 4x), но картинка не должна получиться огромной.
        // Минимум 2x: более мелкий текст иначе читается с ошибками.
        public static int ScaleFor(int width, int height)
        {
            long pixels = (long)width * height;
            int scale = MaxScale;
            while (scale > 2 && !Fits(width, height, pixels, scale, SoftPixels)) scale--;
            if (!Fits(width, height, pixels, scale, HardPixels)) scale = 1;
            return scale;
        }

        private static bool Fits(int width, int height, long pixels, int scale, long budget)
        {
            return pixels * scale * scale <= budget && (long)Math.Max(width, height) * scale <= MaxDimension;
        }

        private static float _dpiScale;

        private static float DpiScale
        {
            get
            {
                if (_dpiScale <= 0)
                {
                    try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) _dpiScale = g.DpiX / 96f; }
                    catch { _dpiScale = 1f; }
                }
                return _dpiScale;
            }
        }
    }
}
