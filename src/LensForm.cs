using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text;
using System.Windows.Forms;

namespace ScreenTranslator
{
    internal sealed class WordBox
    {
        public Rectangle Bounds;
        public string Text;
        public int Line;
        public Font Font;   // только у слов перевода (кегль от исходной строки)
    }

    internal sealed class TransLine
    {
        public Rectangle Box;
        public Bitmap Plate;          // готовая непрозрачная плашка с текстом
        public List<WordBox> Words = new List<WordBox>();
    }

    // «Рамка-объектив»: выделенная область остаётся на экране (замороженный снимок в красивой рамке),
    // слова внутри выделяются мышью и копируются по Ctrl+C, а перевод подменяет строки на месте.
    internal sealed class LensForm : Form
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;
        private const int HTCLIENT = 1;

        private const int ButtonNone = 0;
        private const int ButtonTranslate = 1;
        private const int ButtonLanguage = 2;
        private const int ButtonClose = 3;

        private static readonly Color BorderTop = Color.FromArgb(0xFF, 0x5B, 0x9D, 0xFF);
        private static readonly Color BorderBottom = Color.FromArgb(0xFF, 0xA0, 0x5C, 0xFF);
        private static readonly Color Accent = Color.FromArgb(0xFF, 0x5B, 0x9D, 0xFF);
        private static readonly Color AccentHover = Color.FromArgb(0xFF, 0x74, 0xAF, 0xFF);
        private static readonly Color PillBack = Color.FromArgb(0xFA, 0x1C, 0x1C, 0x20);
        private static readonly Color PillBorder = Color.FromArgb(0xFF, 0x3A, 0x3A, 0x42);
        private static readonly Color PillHover = Color.FromArgb(0xFF, 0x33, 0x33, 0x3A);
        private static readonly Color PlateBack = Color.FromArgb(0xF4, 0x1D, 0x1D, 0x22);
        private static readonly Color PlateBorder = Color.FromArgb(0xFF, 0x38, 0x38, 0x40);
        private static readonly Color SelectFill = Color.FromArgb(0x99, 0x3B, 0x82, 0xF6);
        private static readonly Color HoverFill = Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF);

        private readonly Settings _settings;
        private readonly Bitmap _crop;
        private readonly Rectangle _selection;
        private readonly float _s;
        private readonly int _glow;
        private readonly int _pillH;
        private readonly Font _pillFont;
        private readonly Font _glyphFont;
        private readonly StringFormat _typographic = (StringFormat)StringFormat.GenericTypographic.Clone();
        private readonly StringFormat _measure;

        private Bitmap _base;
        private Bitmap _layer;
        private IntPtr _hdcScreen = IntPtr.Zero;
        private IntPtr _hdcMem = IntPtr.Zero;
        private Rectangle _frame;
        private int _frameHeight;
        private Rectangle _pill;
        private Rectangle _btnTranslate;
        private Rectangle _btnLang;
        private Rectangle _btnClose;
        private bool _pillBelow;
        private bool _pillAbove;

        private OcrText _ocr;
        private List<Rectangle> _origLines = new List<Rectangle>();
        private List<WordBox> _origWords = new List<WordBox>();
        private List<WordBox> _transWords = new List<WordBox>();
        private List<WordBox> _words = new List<WordBox>();
        private List<TransLine> _transLayout = new List<TransLine>();
        private List<Font> _fonts = new List<Font>();
        private List<int> _lastLines = new List<int>();
        private bool[] _selected = new bool[0];
        private bool _noSpaces;
        private string _sourceTag = string.Empty;
        private string _targetCode = "ru";
        private bool _translated;
        private bool _busy;
        private bool _notFound;

        private int _anchor = -1;
        private int _caret = -1;
        private bool _marquee;
        private Point _marqueeStart;
        private Rectangle _marqueeRect;
        private int _hoverWord = -1;
        private int _hoverButton;
        private int _clickCount;
        private int _lastDownTick;
        private Point _lastDownPoint;

        private string _notice = string.Empty;
        private string _noticeShown = string.Empty;   // обрезанный до предельной ширины текст уведомления
        private string _noticeCompact = string.Empty; // ещё короче — для показа на кнопке «Перевести»
        private int _noticeWidth;
        private bool _noticeFits;                     // уведомление помещается в пилюле рядом с кнопками
        private bool _noticeError;
        private int _alpha = 255;
        private System.Windows.Forms.Timer _fadeTimer;
        private System.Windows.Forms.Timer _noticeTimer;
        private ContextMenuStrip _langMenu;

        public event Action<string> TranslateRequested;

        public LensForm(Settings settings, Bitmap crop, Rectangle selection)
        {
            _settings = settings;
            _crop = crop;
            _selection = selection;
            _targetCode = Languages.Find(settings.TargetLanguage) != null ? settings.TargetLanguage : "ru";

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            IntPtr handle = Handle; // создать окно заранее, чтобы узнать DPI
            _s = DeviceDpi / 96f;
            _frameHeight = _selection.Height;
            _glow = P(22);
            _pillH = P(40);
            _pillFont = new Font("Segoe UI", 9.5f * _s, FontStyle.Regular, GraphicsUnit.Point);
            _glyphFont = new Font(Theme.GlyphFont, 9f * _s, FontStyle.Regular, GraphicsUnit.Point);
            _measure = (StringFormat)StringFormat.GenericTypographic.Clone();
            _measure.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

            ComputeLayout();
            BuildLanguageMenu();
            RenderBase();
            Render();
            Show();
            Native.RaiseTopMost(Handle);
            FadeIn();
        }

        public string TargetCode
        {
            get { return _targetCode; }
        }


        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // NOACTIVATE: «стекло» никогда не забирает фокус у приложения — клавиши обрабатывает глобальный хук.
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        private int P(int value)
        {
            return (int)Math.Round(value * _s);
        }

        // ---------- геометрия ----------

        private void ComputeLayout()
        {
            Rectangle work = Screen.FromRectangle(_selection).WorkingArea;
            int translateW = P(104), langW = P(66), closeW = P(32), gap = P(6), pad = P(6);
            int buttonsW = pad + translateW + gap + langW + gap + closeW + pad;
            int noticeW = _noticeWidth > 0 ? _noticeWidth + 2 * P(12) : 0;

            // Пилюля с кнопками — под рамкой; если снизу места нет — над рамкой; иначе поверх нижнего края рамки.
            _pillBelow = _selection.Bottom + _glow + _pillH <= work.Bottom;
            _pillAbove = !_pillBelow && _selection.Top - _glow - _pillH - P(4) >= work.Top;

            // Ширина и положение окна считаются без уведомления: когда оно появляется или исчезает,
            // меняется только правый край окна, и координаты слов внутри не сдвигаются.
            int w = Math.Max(_selection.Width + 2 * _glow, buttonsW + 2 * P(4));
            int h = _frameHeight + 2 * _glow + (_pillBelow || _pillAbove ? _pillH : 0) + (_pillAbove ? P(4) : 0);
            int left = _selection.Left + _selection.Width / 2 - w / 2;
            int top = _selection.Top - _glow - (_pillAbove ? _pillH + P(4) : 0);
            left = Math.Max(work.Left, Math.Min(left, work.Right - w));   // окно не выходит за правый край экрана
            _frame = new Rectangle(_selection.Left - left, _selection.Top - top, _selection.Width, _frameHeight);

            // пилюля — по центру под рамкой, но не за краем экрана
            int minPillX = Math.Max(P(4), work.Left - left + P(4));
            int maxPillX = Math.Max(minPillX, Math.Min(w - buttonsW - P(4), work.Right - left - buttonsW - P(4)));
            int pillX = Math.Max(minPillX, Math.Min(maxPillX, _frame.Left + _frame.Width / 2 - buttonsW / 2));
            // уведомление («Скопировано», ошибка) отрастает справа от кнопок, кнопки остаются на месте;
            // не помещается до края экрана — пилюля уходит влево, а если и там места нет,
            // текст уведомления показывается прямо на кнопке «Перевести»
            _noticeFits = false;
            if (noticeW > 0)
            {
                int room = work.Right - P(4) - (left + pillX + buttonsW);
                int shift = Math.Min(Math.Max(0, noticeW - room), pillX - minPillX);
                pillX -= shift;
                room += shift;
                _noticeFits = room >= noticeW;
                if (_noticeFits) w = Math.Max(w, pillX + buttonsW + noticeW + P(4));
            }
            int pillY = _pillBelow ? _frame.Bottom + P(2)
                : _pillAbove ? _frame.Top - P(4) - _pillH
                : Math.Max(_frame.Top + P(4), _frame.Bottom - _pillH - P(4));
            _pill = new Rectangle(pillX, pillY, buttonsW + (_noticeFits ? noticeW : 0), _pillH);
            int buttonHeight = _pillH - 2 * pad;
            int bx = _pill.Left + pad;
            _btnTranslate = new Rectangle(bx, _pill.Top + pad, translateW, buttonHeight);
            bx += translateW + gap;
            _btnLang = new Rectangle(bx, _pill.Top + pad, langW, buttonHeight);
            bx += langW + gap;
            _btnClose = new Rectangle(bx, _pill.Top + pad, closeW, buttonHeight);
            Bounds = new Rectangle(left, top, w, h);
        }

        private int ButtonAt(Point p)
        {
            if (_btnTranslate.Contains(p)) return ButtonTranslate;
            if (_btnLang.Contains(p)) return ButtonLanguage;
            if (_btnClose.Contains(p)) return ButtonClose;
            return ButtonNone;
        }

        private int WordAt(Point p)
        {
            int best = -1, bestArea = int.MaxValue;
            for (int i = 0; i < _words.Count; i++)
            {
                Rectangle b = _words[i].Bounds;
                b.Inflate(P(2), P(2));
                if (!b.Contains(p)) continue;
                int area = b.Width * b.Height;
                if (area < bestArea) { best = i; bestArea = area; }
            }
            return best;
        }

        // Ближайшее слово по позиции — чтобы протягивание «за конец строки» выделяло до последнего слова.
        private int NearestWord(Point p)
        {
            int exact = WordAt(p);
            if (exact >= 0) return exact;
            if (_words.Count == 0) return -1;
            int best = 0;
            long bestDistance = long.MaxValue;
            for (int i = 0; i < _words.Count; i++)
            {
                Rectangle b = _words[i].Bounds;
                int dx = Math.Max(0, Math.Max(b.Left - p.X, p.X - b.Right));
                int dy = Math.Max(0, Math.Max(b.Top - p.Y, p.Y - b.Bottom));
                long distance = (long)dy * 16 * dy + (long)dx * dx;
                if (distance < bestDistance) { bestDistance = distance; best = i; }
            }
            return best;
        }

        private bool HitShape(Point p)
        {
            if (_pill.Contains(p)) return true;
            return _frame.Contains(p) && InRounded(_frame, p, P(10));
        }

        private static bool InRounded(Rectangle r, Point p, int radius)
        {
            bool cornerZone = (p.X < r.Left + radius || p.X > r.Right - radius - 1) &&
                              (p.Y < r.Top + radius || p.Y > r.Bottom - radius - 1);
            if (!cornerZone) return true;
            int cx = p.X < r.Left + radius ? r.Left + radius : r.Right - radius - 1;
            int cy = p.Y < r.Top + radius ? r.Top + radius : r.Bottom - radius - 1;
            return (p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy) <= radius * radius;
        }

        // За пределами рамки и пилюли окно прозрачно и для кликов — они уходят окну под ним.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                long l = m.LParam.ToInt64();
                var screen = new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF));
                m.Result = (IntPtr)(HitShape(PointToClient(screen)) ? HTCLIENT : HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        public bool ContainsScreenPoint(Point screenPoint)
        {
            return HitShape(PointToClient(screenPoint));
        }

        // ---------- отрисовка (UpdateLayeredWindow) ----------

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _hdcScreen = Native.GetDC(IntPtr.Zero);
            _hdcMem = Native.CreateCompatibleDC(_hdcScreen);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_hdcMem != IntPtr.Zero) { Native.DeleteDC(_hdcMem); _hdcMem = IntPtr.Zero; }
            if (_hdcScreen != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _hdcScreen); _hdcScreen = IntPtr.Zero; }
            base.OnHandleDestroyed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        private static GraphicsPath Rounded(Rectangle r, int inflate, int radius)
        {
            Rectangle rect = r;
            rect.Inflate(inflate, inflate);
            if (rect.Width < 2) rect.Width = 2;
            if (rect.Height < 2) rect.Height = 2;
            if (radius < 1) radius = 1;
            if (radius * 2 > rect.Width) radius = rect.Width / 2;
            if (radius * 2 > rect.Height) radius = rect.Height / 2;
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // Статичная часть: мягкая тень, замороженный снимок, градиентная рамка.
        private void RenderBase()
        {
            if (_frame.Width < 2 || _frame.Height < 2) return;
            if (_base != null) _base.Dispose();
            if (_layer != null) _layer.Dispose();
            _base = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_base))
            {
                g.Clear(Color.FromArgb(0, 0, 0, 0));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;

                for (int i = _glow; i >= 2; i -= 2)
                {
                    float t = (float)i / _glow;
                    int a = (int)(72 * (1 - t) * (1 - t));
                    using (var pen = new Pen(Color.FromArgb(a, 0, 0, 0), 2.5f))
                    using (var path = Rounded(_frame, i, P(14))) g.DrawPath(pen, path);
                }

                var state = g.Save();
                using (var clip = Rounded(_frame, -1, P(10)))
                {
                    g.SetClip(clip);
                    int cropHeight = Math.Min(_frame.Height, _crop.Height);
                    if (cropHeight < _frame.Height)
                        g.FillRectangle(new SolidBrush(PlateBack), _frame.X, _frame.Y + cropHeight - 1, _frame.Width, _frame.Height - cropHeight + 1);
                    g.DrawImage(_crop, new Rectangle(_frame.X - 1, _frame.Y - 1, _frame.Width + 2, cropHeight + 2),
                        new Rectangle(0, 0, _crop.Width, cropHeight), GraphicsUnit.Pixel);
                }
                g.Restore(state);
            }
            _layer = new Bitmap(_base.Width, _base.Height, PixelFormat.Format32bppPArgb);
        }

        private void Render()
        {
            if (_base == null || _layer == null || !IsHandleCreated || _hdcMem == IntPtr.Zero) return;
            using (var g = Graphics.FromImage(_layer))
            {
                g.Clear(Color.FromArgb(0, 0, 0, 0));
                g.DrawImageUnscaled(_base, 0, 0);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                var state = g.Save();
                using (var clip = Rounded(_frame, -2, P(9))) g.SetClip(clip);
                if (_translated) DrawTranslation(g); else DrawSelection(g);
                if (_marquee) DrawMarquee(g);
                g.Restore(state);

                DrawBorder(g);
                DrawPill(g);
            }
            Push();
        }

        // Рамка рисуется поверх содержимого: плашки перевода и выделение заходят под неё, а не через неё.
        private void DrawBorder(Graphics g)
        {
            if (_frame.Width < 2 || _frame.Height < 2) return;
            using (var path = Rounded(_frame, -1, P(10)))
            using (var brush = new LinearGradientBrush(_frame, BorderTop, BorderBottom, LinearGradientMode.ForwardDiagonal))
            using (var pen = new Pen(brush, Math.Max(2f, 2.5f * _s))) g.DrawPath(pen, path);
        }

        private void Push()
        {
            IntPtr hBitmap = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBitmap = _layer.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(_hdcMem, hBitmap);
                var topLeft = new Native.POINT(Left, Top);
                var size = new Native.SIZE(_layer.Width, _layer.Height);
                var source = new Native.POINT(0, 0);
                var blend = new Native.BLENDFUNCTION
                {
                    BlendOp = Native.AC_SRC_OVER,
                    SourceConstantAlpha = (byte)_alpha,
                    AlphaFormat = Native.AC_SRC_ALPHA
                };
                Native.UpdateLayeredWindow(Handle, _hdcScreen, ref topLeft, ref size, _hdcMem, ref source, 0, ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                if (old != IntPtr.Zero) Native.SelectObject(_hdcMem, old);
                if (hBitmap != IntPtr.Zero) Native.DeleteObject(hBitmap);
            }
        }

        private void FadeIn()
        {
            _alpha = 60;
            Push();
            _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _fadeTimer.Tick += delegate
            {
                _alpha = Math.Min(255, _alpha + 65);
                Push();
                if (_alpha >= 255)
                {
                    _fadeTimer.Stop();
                    Native.RaiseTopMost(Handle);   // поверх окон, которые могли появиться за время показа
                }
            };
            _fadeTimer.Start();
        }

        private void DrawSelection(Graphics g)
        {
            using (var hover = new SolidBrush(HoverFill))
            using (var select = new SolidBrush(SelectFill))
            {
                for (int i = 0; i < _words.Count; i++)
                {
                    Rectangle b = _words[i].Bounds;
                    b.Inflate(P(2), P(1));
                    if (i < _selected.Length && _selected[i]) g.FillRectangle(select, b);
                    else if (i == _hoverWord && !_marquee && _anchor < 0) g.FillRectangle(hover, b);
                }
            }
        }

        private void DrawMarquee(Graphics g)
        {
            var r = _marqueeRect;
            using (var fill = new SolidBrush(Color.FromArgb(0x28, 0x3B, 0x82, 0xF6))) g.FillRectangle(fill, r);
            using (var pen = new Pen(Color.FromArgb(0xCC, 0x3B, 0x82, 0xF6)) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, r);
        }

        private void DrawTranslation(Graphics g)
        {
            foreach (TransLine line in _transLayout)
            {
                if (line.Plate == null) continue;
                var state = g.Save();
                using (var clip = Rounded(line.Box, 0, P(6))) g.SetClip(clip);
                g.DrawImageUnscaled(line.Plate, line.Box.X, line.Box.Y);
                g.Restore(state);
                using (var path = Rounded(line.Box, 0, P(6)))
                using (var pen = new Pen(PlateBorder)) g.DrawPath(pen, path);
            }
        }

        private void DrawPill(Graphics g)
        {
            Rectangle pill = _pill;
            var buffer = new Bitmap(Math.Max(1, pill.Width), Math.Max(1, pill.Height), PixelFormat.Format32bppRgb);
            using (var pg = Graphics.FromImage(buffer))
            {
                pg.Clear(Color.FromArgb(0xFF, PillBack));
                pg.SmoothingMode = SmoothingMode.AntiAlias;
                pg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                pg.TranslateTransform(-pill.X, -pill.Y);
                DrawPillButtons(pg);
                DrawPillNotice(pg);
            }
            var state = g.Save();
            using (var clip = Rounded(pill, 0, pill.Height / 2)) g.SetClip(clip);
            g.DrawImageUnscaled(buffer, pill.X, pill.Y);
            g.Restore(state);
            buffer.Dispose();
            using (var path = Rounded(pill, 0, pill.Height / 2))
            using (var pen = new Pen(PillBorder)) g.DrawPath(pen, path);
        }

        // Уведомление — в правой части пилюли, за кнопками, отделяется тонкой чертой.
        private void DrawPillNotice(Graphics pg)
        {
            if (_noticeWidth <= 0 || !_noticeFits) return;
            int x = _pill.Right - _noticeWidth - P(12);
            using (var pen = new Pen(PillBorder)) pg.DrawLine(pen, x - P(8), _pill.Top + P(9), x - P(8), _pill.Bottom - P(9));
            using (var brush = new SolidBrush(_noticeError ? Theme.Error : Theme.Text))
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                pg.DrawString(_noticeShown, _pillFont, brush, new RectangleF(x, _pill.Top, _noticeWidth + 2, _pill.Height), format);
        }

        private void DrawPillButtons(Graphics g)
        {
            bool canTranslate = _origWords.Count > 0 && !_notFound;
            bool compact = _noticeWidth > 0 && !_noticeFits;   // уведомлению нет места рядом — показываем на кнопке
            string translateText = compact ? _noticeCompact : _busy ? "…" : _translated ? "Оригинал" : "Перевести";
            Color translateBack, translateFore;
            if (compact && _noticeError) { translateBack = PillHover; translateFore = Theme.Error; }
            else if (_busy || compact) { translateBack = Color.FromArgb(0xFF, 0x33, 0x4A, 0x6E); translateFore = Theme.Text; }
            else if (_translated || !canTranslate) { translateBack = _hoverButton == ButtonTranslate ? PillHover : Color.Transparent; translateFore = canTranslate ? Theme.Text : Theme.Muted; }
            else { translateBack = _hoverButton == ButtonTranslate ? AccentHover : Accent; translateFore = Color.White; }
            DrawPillText(g, _btnTranslate, translateText, _pillFont, translateBack, translateFore);
            DrawPillText(g, _btnLang, Languages.ShortName(Languages.Find(_targetCode)) + " ▾", _pillFont,
                _hoverButton == ButtonLanguage ? PillHover : Color.Transparent, Theme.Text);
            DrawPillText(g, _btnClose, Theme.GlyphClose, _glyphFont,
                _hoverButton == ButtonClose ? PillHover : Color.Transparent, Theme.Text);
        }

        private void DrawPillText(Graphics g, Rectangle rect, string text, Font font, Color back, Color fore)
        {
            if (back.A > 0)
            {
                using (var path = Rounded(rect, 0, rect.Height / 2))
                using (var brush = new SolidBrush(back)) g.FillPath(brush, path);
            }
            using (var brush = new SolidBrush(fore))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, font, brush, rect, format);
        }

        private void ShowNotice(string text, bool error, bool autoHide)
        {
            _notice = text;
            _noticeError = error;
            if (_noticeTimer != null) { _noticeTimer.Stop(); _noticeTimer.Dispose(); _noticeTimer = null; }
            if (autoHide)
            {
                _noticeTimer = new System.Windows.Forms.Timer { Interval = 1800 };
                _noticeTimer.Tick += delegate { HideNotice(); };
                _noticeTimer.Start();
            }
            LayoutNotice();
        }

        private void HideNotice()
        {
            if (_noticeTimer != null) { _noticeTimer.Stop(); _noticeTimer.Dispose(); _noticeTimer = null; }
            if (_notice.Length == 0) return;
            _notice = string.Empty;
            LayoutNotice();
        }

        // Уведомление меняет ширину пилюли и окна — пересчитываем раскладку и перерисовываем всё.
        private void LayoutNotice()
        {
            MeasureNotice();
            Rectangle before = Bounds;
            ComputeLayout();
            if (Bounds != before) RenderBase();
            Render();
        }

        // Длинное уведомление обрезается до ~340 px. Ширина нужна для раскладки, поэтому текст меряется один раз при показе.
        private void MeasureNotice()
        {
            _noticeShown = string.Empty;
            _noticeCompact = string.Empty;
            _noticeWidth = 0;
            if (_notice.Length == 0) return;
            using (var bmp = new Bitmap(1, 1, PixelFormat.Format32bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                string notice = _notice;
                int max = P(340);
                while (notice.Length > 1 && g.MeasureString(notice + "…", _pillFont, new PointF(0, 0), _typographic).Width > max)
                    notice = notice.Substring(0, notice.Length - 1);
                if (notice != _notice) notice += "…";
                _noticeShown = notice;
                _noticeWidth = (int)Math.Ceiling((double)g.MeasureString(notice, _pillFont, new PointF(0, 0), _typographic).Width);
                // вариант для кнопки «Перевести»: уведомление обрезается до её ширины
                string compact = notice;
                while (compact.Length > 1 && g.MeasureString(compact + "…", _pillFont, new PointF(0, 0), _typographic).Width > P(104) - 2 * P(5))
                    compact = compact.Substring(0, compact.Length - 1);
                _noticeCompact = compact == notice ? notice : compact + "…";
            }
        }

        // ---------- данные ----------

        private Rectangle Shift(Rectangle r)
        {
            return new Rectangle(r.X + _frame.Left, r.Y + _frame.Top, r.Width, r.Height);
        }

        public void SetRecognized(OcrText ocr)
        {
            HideNotice();
            if (ocr == null || ocr.Lines.Count == 0)
            {
                SetNotFound();
                return;
            }
            _ocr = ocr;
            _sourceTag = ocr.LanguageTag;
            _noSpaces = ocr.NoSpaces;
            _origLines = new List<Rectangle>();
            _origWords = new List<WordBox>();
            for (int i = 0; i < ocr.Lines.Count; i++)
            {
                OcrLineData line = ocr.Lines[i];
                _origLines.Add(Shift(line.Bounds));
                foreach (OcrWordData word in line.Words)
                    _origWords.Add(new WordBox { Text = word.Text, Bounds = Shift(word.Bounds), Line = i });
            }
            _words = _origWords;
            ClearSelection();
            Render();
        }

        public void SetNotFound()
        {
            _notFound = true;
            ShowNotice("Текст не найден", true, false);
        }

        public void SetTranslation(string translated)
        {
            _busy = false;
            HideNotice();
            RestoreFrame();
            BuildTranslationLayout(SplitLines(translated));
            _translated = true;
            _words = _transWords;
            ClearSelection();
            Render();
        }

        public void SetError(string message)
        {
            _busy = false;
            ShowNotice(message, true, true);
        }

        private static List<string> SplitLines(string text)
        {
            var result = new List<string>();
            foreach (string part in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                string line = part.Trim();
                if (line.Length > 0 || result.Count > 0) result.Add(line);
            }
            while (result.Count > 0 && result[result.Count - 1].Length == 0) result.RemoveAt(result.Count - 1);
            return result;
        }

        // Раскладка перевода. Разреженный текст (меню, подписи) — отдельная плашка на каждой строке;
        // плотный абзац или перевод с переносами — одна карточка поверх текста, строки сохраняют отступы.
        private void BuildTranslationLayout(List<string> parts)
        {
            DisposeLayout();
            _transLayout = new List<TransLine>();
            _transWords = new List<WordBox>();
            if (parts.Count == 0 || _lastLines.Count == 0) return;

            const int PadX = 12, PadY = 5, Inset = 9;
            int padX = P(PadX), padY = P(PadY), inset = P(Inset);
            int count = _lastLines.Count;
            bool perLine = parts.Count == count;
            int contentBottom = _frame.Bottom;

            using (var g = Graphics.FromImage(_layer))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                int maxRight = _frame.Right - P(6);

                // Помещается ли перевод построчно: каждая строка в одну линию и не наезжает на следующую.
                bool separate = perLine;
                if (separate)
                {
                    for (int k = 0; k < count && separate; k++)
                    {
                        Rectangle orig = _origLines[_lastLines[k]];
                        int width = Math.Max(P(60), Math.Min(maxRight - (orig.Left - padX), orig.Width + 2 * padX));
                        using (Font font = FontFor(orig.Height))
                        {
                            SizeF size = g.MeasureString(parts[k], font, new PointF(0, 0), _typographic);
                            int cardBottom = orig.Top - padY + (int)Math.Max(orig.Height + 2 * padY, Math.Ceiling((double)size.Height) + 2 * P(4));
                            bool fitsWidth = size.Width <= width - 2 * P(4);
                            bool fitsHeight = k + 1 >= count || cardBottom <= _origLines[_lastLines[k + 1]].Top - padY;
                            if (!fitsWidth || !fitsHeight) separate = false;
                        }
                    }
                }

                if (separate)
                {
                    for (int k = 0; k < count; k++)
                    {
                        Rectangle orig = _origLines[_lastLines[k]];
                        int x = orig.Left - padX, y = orig.Top - padY;
                        int width = Math.Max(P(60), Math.Min(maxRight - x, orig.Width + 2 * padX));
                        Font font = Track(FontFor(orig.Height));
                        List<WordBox> words = LayoutWords(g, parts[k], font, x + P(4), y + P(4), width - 2 * P(4), k);
                        int right = x, bottom = y;
                        foreach (WordBox w in words) { right = Math.Max(right, w.Bounds.Right); bottom = Math.Max(bottom, w.Bounds.Bottom); }
                        var card = new TransLine
                        {
                            Words = words,
                            Box = new Rectangle(x, y, Math.Min(maxRight - x, Math.Max(right + P(4) - x, width)), Math.Max(orig.Height + 2 * padY, bottom + P(4) - y))
                        };
                        _transLayout.Add(card);
                        _transWords.AddRange(words);
                        contentBottom = Math.Max(contentBottom, card.Box.Bottom);
                    }
                }
                else
                {
                    // одна карточка на всё; если строк перевода меньше, чем исходных, — склеиваем их пробелами
                    var lines = new List<string>();
                    if (perLine) lines.AddRange(parts);
                    else lines.Add(string.Join(" ", parts.ToArray()).Trim());

                    Rectangle bounds = _origLines[_lastLines[0]];
                    foreach (int li in _lastLines)
                    {
                        Rectangle r = _origLines[li];
                        bounds = Rectangle.FromLTRB(Math.Min(bounds.Left, r.Left), Math.Min(bounds.Top, r.Top), Math.Max(bounds.Right, r.Right), Math.Max(bounds.Bottom, r.Bottom));
                    }
                    int left = Math.Max(_frame.Left + P(2), bounds.Left - padX);
                    int right = Math.Min(maxRight, Math.Max(bounds.Right + padX, left + P(120)));
                    int top = bounds.Top - padY;

                    var card = new TransLine();
                    int cursor = top + inset, rightMost = left + inset;
                    for (int k = 0; k < lines.Count; k++)
                    {
                        Rectangle orig = perLine ? _origLines[_lastLines[k]] : bounds;
                        Font font = Track(FontFor(orig.Height));
                        int rowHeight = (int)Math.Ceiling(font.GetHeight(g));
                        // отступ строки относительно карточки сохраняем, если остаётся место
                        int x = Math.Max(left + inset, Math.Min(orig.Left, right - P(60)));
                        List<WordBox> words = LayoutWords(g, lines[k], font, x, cursor, right - inset - x, perLine ? k : 0);
                        int rows = 0;
                        foreach (WordBox w in words) rows = Math.Max(rows, (w.Bounds.Bottom - cursor + rowHeight - 1) / rowHeight);
                        card.Words.AddRange(words);
                        cursor += Math.Max(1, rows) * rowHeight + P(3);
                        foreach (WordBox w in words) rightMost = Math.Max(rightMost, w.Bounds.Right);
                    }
                    int cardBottom = Math.Max(bounds.Bottom + padY, cursor - P(3) + inset);
                    int cardWidth = Math.Min(maxRight - left, Math.Max(rightMost + inset - left, bounds.Width + 2 * padX));
                    card.Box = new Rectangle(left, top, cardWidth, cardBottom - top);
                    // узкие полоски оригинала между карточкой и рамкой выглядят как огрех — карточка дотягивается до рамки;
                    // край рамки обрежет её по своей форме и накроет сверху
                    int boxLeft = left - (_frame.Left + P(2)) <= P(24) ? _frame.Left : left;
                    int boxTop = top - (_frame.Top + P(2)) <= P(24) ? _frame.Top : top;
                    int boxRight = maxRight - card.Box.Right <= P(24) ? _frame.Right : card.Box.Right;
                    int boxBottom = _frame.Bottom - card.Box.Bottom <= P(24) ? _frame.Bottom : card.Box.Bottom;
                    card.Box = Rectangle.FromLTRB(boxLeft, boxTop, Math.Max(boxRight, card.Box.Right), Math.Max(boxBottom, card.Box.Bottom));
                    _transLayout.Add(card);
                    _transWords.AddRange(card.Words);
                    // высоту рамки задаёт сам текст, а не прилипание карточки к краю — иначе рамка доращивается лишние 4 px
                    contentBottom = Math.Max(contentBottom, cardBottom);
                }
            }
            FitFrame(contentBottom);
            foreach (TransLine line in _transLayout) RenderPlate(line);
        }

        // Кегль перевода — от высоты исходной строки, но не мельче 12 px.
        private Font FontFor(int lineHeight)
        {
            return new Font("Segoe UI", Math.Max(12f, lineHeight * 0.82f), FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private Font Track(Font font)
        {
            _fonts.Add(font);
            return font;
        }

        // Раскладывает слова по строкам внутри ширины; прямоугольники слов нужны для выделения и отрисовки.
        private List<WordBox> LayoutWords(Graphics g, string text, Font font, int x, int y, int maxWidth, int lineIndex)
        {
            var words = new List<WordBox>();
            maxWidth = Math.Max(P(40), maxWidth);
            float rowHeight = (float)Math.Ceiling(font.GetHeight(g));
            float space = g.MeasureString(" ", font, new PointF(0, 0), _measure).Width;
            float cx = x, cy = y;
            foreach (string word in text.Split(' '))
            {
                if (word.Length == 0) continue;
                SizeF ws = g.MeasureString(word, font, new PointF(0, 0), _typographic);
                if (cx > x && cx + ws.Width > x + maxWidth)
                {
                    cx = x;
                    cy += rowHeight;
                }
                words.Add(new WordBox
                {
                    Text = word,
                    Font = font,
                    Line = lineIndex,
                    Bounds = new Rectangle((int)Math.Round((double)cx), (int)Math.Round((double)cy), (int)Math.Ceiling((double)ws.Width), (int)rowHeight)
                });
                cx += ws.Width + space;
            }
            return words;
        }

        // Если перевод не помещается в исходную высоту — рамка доращивается вниз до края экрана.
        private void FitFrame(int contentBottom)
        {
            Rectangle work = Screen.FromRectangle(Bounds).WorkingArea;
            int maxFrameHeight = work.Bottom - _frame.Top - (_pillBelow ? _pillH : 0) - P(2);
            int needed = Math.Min(maxFrameHeight, Math.Max(_selection.Height, contentBottom - _frame.Top + P(4)));
            if (needed == _frameHeight) return;
            _frameHeight = needed;
            ComputeLayout();
            RenderBase();
        }

        // Возврат к оригиналу: плашки и шрифты перевода освобождаются, рамка снова высотой с выделение.
        private void RestoreFrame()
        {
            DisposeLayout();
            if (_frameHeight == _selection.Height) return;
            _frameHeight = _selection.Height;
            ComputeLayout();
            RenderBase();
        }

        // Плашка рисуется на непрозрачном буфере: только там возможен ClearType,
        // иначе тонкий текст на полупрозрачном слое получается тусклым.
        private void RenderPlate(TransLine line)
        {
            var plate = new Bitmap(Math.Max(1, line.Box.Width), Math.Max(1, line.Box.Height), PixelFormat.Format32bppRgb);
            using (var pg = Graphics.FromImage(plate))
            {
                pg.Clear(Color.FromArgb(0xFF, PlateBack));
                pg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                pg.TranslateTransform(-line.Box.X, -line.Box.Y);
                using (var brush = new SolidBrush(Theme.Text))
                {
                    foreach (WordBox w in line.Words)
                        pg.DrawString(w.Text, w.Font, brush, new PointF(w.Bounds.X, w.Bounds.Y), _typographic);
                }
            }
            line.Plate = plate;
        }

        private void DisposeLayout()
        {
            foreach (TransLine line in _transLayout) if (line.Plate != null) line.Plate.Dispose();
            foreach (Font font in _fonts) font.Dispose();
            _fonts = new List<Font>();
            _transLayout = new List<TransLine>();
        }

        private void ClearSelection()
        {
            _selected = new bool[_words.Count];
            _anchor = -1;
            _caret = -1;
        }

        private void SetRange(int lo, int hi)
        {
            for (int i = 0; i < _selected.Length; i++) _selected[i] = i >= lo && i <= hi;
            _anchor = lo;
            _caret = hi;
        }

        public void SelectLine(int line)
        {
            int lo = -1, hi = -1;
            for (int i = 0; i < _words.Count; i++)
            {
                if (_words[i].Line != line) continue;
                if (lo < 0) lo = i;
                hi = i;
            }
            if (lo >= 0) SetRange(lo, hi);
        }

        private void SelectMarquee()
        {
            for (int i = 0; i < _words.Count; i++) _selected[i] = _words[i].Bounds.IntersectsWith(_marqueeRect);
        }

        private string JoinWords(Func<int, bool> picked, bool byLine)
        {
            var sb = new StringBuilder();
            int lastLine = -1;
            bool first = true;
            for (int i = 0; i < _words.Count; i++)
            {
                if (!picked(i)) continue;
                WordBox w = _words[i];
                if (byLine && w.Line != lastLine)
                {
                    if (!first) sb.Append("\r\n");
                    lastLine = w.Line;
                }
                else if (!first && !_noSpaces)
                {
                    sb.Append(' ');
                }
                first = false;
                sb.Append(w.Text);
            }
            return sb.ToString();
        }

        private string SelectedText()
        {
            return JoinWords(i => i < _selected.Length && _selected[i], true);
        }

        private string AllText()
        {
            return JoinWords(i => true, true);
        }

        private List<int> SelectedLinesOrAll()
        {
            var set = new SortedSet<int>();
            for (int i = 0; i < _selected.Length && i < _origWords.Count; i++)
                if (_selected[i]) set.Add(_origWords[i].Line);
            if (set.Count == 0) for (int i = 0; i < _origLines.Count; i++) set.Add(i);
            return new List<int>(set);
        }

        // ---------- перевод ----------

        public void RequestTranslate()
        {
            if (_busy || _notFound || _origWords.Count == 0) return;
            RequestTranslate(SelectedLinesOrAll());
        }

        private void RequestTranslate(List<int> lines)
        {
            if (_busy || _notFound || lines.Count == 0 || _ocr == null) return;
            _lastLines = lines;
            if (SameLanguage(_sourceTag, _targetCode))
            {
                ShowNotice("Язык текста совпадает с языком перевода", false, true);
                return;
            }
            var text = new StringBuilder();
            foreach (int li in lines)
            {
                if (text.Length > 0) text.Append('\n');
                text.Append(_ocr.LineText(li));
            }
            if (text.ToString().Trim().Length == 0) return;
            Action<string> handler = TranslateRequested;
            if (handler == null) return;
            Log.Write("Translate requested (" + _sourceTag + "→" + _targetCode + "): " + PreviewForLog(text.ToString()));
            _busy = true;
            ShowNotice("Перевод…", false, false);
            handler(text.ToString());
        }

        // Сравниваются сами языки без региона: en-US и en-GB, pt-BR и pt — один язык.
        private static bool SameLanguage(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.Split('-')[0].Split('_')[0], b.Split('-')[0].Split('_')[0], StringComparison.OrdinalIgnoreCase);
        }

        public void ToggleTranslate()
        {
            if (_busy) return;
            if (_translated)
            {
                _translated = false;
                _words = _origWords;
                ClearSelection();
                RestoreFrame();
                Render();
                return;
            }
            RequestTranslate();
        }

        private void PickLanguage(string code)
        {
            _targetCode = code;
            if (_translated && _lastLines.Count > 0)
            {
                _translated = false;
                _words = _origWords;
                ClearSelection();
                RestoreFrame();
                RequestTranslate(_lastLines);
            }
            Render();
        }

        private void BuildLanguageMenu()
        {
            _langMenu = new ContextMenuStrip();
            foreach (TargetLanguage lang in Languages.All)
            {
                var item = new ToolStripMenuItem(lang.Name) { Tag = lang.Code };
                item.Click += delegate(object sender, EventArgs e) { PickLanguage((string)((ToolStripItem)sender).Tag); };
                _langMenu.Items.Add(item);
            }
            Theme.StyleMenu(_langMenu);
            _langMenu.Closed += delegate { Render(); };
        }

        private void ShowLanguageMenu()
        {
            foreach (ToolStripItem item in _langMenu.Items)
            {
                var menuItem = (ToolStripMenuItem)item;
                menuItem.Checked = (string)menuItem.Tag == _targetCode;
            }
            // меню открывается в сторону от рамки: вниз, если пилюля под рамкой, и вверх — если над ней или поверх неё
            bool openBelow = _pillBelow;
            Point anchor = openBelow ? new Point(_btnLang.Left, _pill.Bottom + P(2)) : new Point(_btnLang.Left, _pill.Top - P(2));
            _langMenu.Show(this, anchor, openBelow ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.AboveLeft);
        }

        // ---------- мышь и клавиатура ----------

        public bool HasSelection
        {
            get
            {
                foreach (bool s in _selected) if (s) return true;
                return false;
            }
        }

        public void SelectAll()
        {
            if (_words.Count > 0) { SetRange(0, _words.Count - 1); Render(); }
        }

        public void CopySelection()
        {
            string text = SelectedText();
            if (text.Length == 0) text = AllText();
            if (text.Length == 0) return;
            if (ClipboardHelper.SetText(text))
            {
                Log.Write("Copied " + text.Length + " chars: " + PreviewForLog(text));
                ShowNotice("Скопировано", false, true);
            }
            else ShowNotice("Буфер обмена занят другим приложением", true, true);
        }

        private static string PreviewForLog(string text)
        {
            string one = text.Replace("\r", " ").Replace("\n", " ");
            return one.Length > 60 ? one.Substring(0, 60) + "…" : one;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left) return;

            int tick = Environment.TickCount;
            int dx = e.X - _lastDownPoint.X, dy = e.Y - _lastDownPoint.Y;
            _clickCount = unchecked(tick - _lastDownTick) < SystemInformation.DoubleClickTime && dx * dx + dy * dy < P(8) * P(8) ? _clickCount + 1 : 1;
            _lastDownTick = tick;
            _lastDownPoint = e.Location;

            if (ButtonAt(e.Location) != ButtonNone || !HitShape(e.Location)) return;

            int word = WordAt(e.Location);
            if (word >= 0)
            {
                _marquee = false;
                if (_clickCount >= 3) SetRange(0, _words.Count - 1);
                else if (_clickCount == 2) SelectLine(_words[word].Line);
                else SetRange(word, word);
            }
            else
            {
                _marquee = true;
                _marqueeStart = e.Location;
                _marqueeRect = new Rectangle(e.X, e.Y, 0, 0);
                ClearSelection();
            }
            Render();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool dragging = e.Button == MouseButtons.Left;
            int hoverWord = dragging ? -1 : WordAt(e.Location);
            int hoverButton = ButtonAt(e.Location);
            bool changed = hoverWord != _hoverWord || hoverButton != _hoverButton;
            _hoverWord = hoverWord;
            _hoverButton = hoverButton;
            Cursor = hoverButton != ButtonNone ? Cursors.Hand : _frame.Contains(e.Location) ? Cursors.IBeam : Cursors.Arrow;

            if (dragging)
            {
                if (_marquee)
                {
                    _marqueeRect = Rectangle.FromLTRB(Math.Min(_marqueeStart.X, e.X), Math.Min(_marqueeStart.Y, e.Y), Math.Max(_marqueeStart.X, e.X), Math.Max(_marqueeStart.Y, e.Y));
                    SelectMarquee();
                    changed = true;
                }
                else if (_anchor >= 0)
                {
                    int caret = NearestWord(e.Location);
                    if (caret != _caret && caret >= 0)
                    {
                        SetRange(Math.Min(_anchor, caret), Math.Max(_anchor, caret));
                        changed = true;
                    }
                }
            }
            if (changed) Render();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            bool wasMarquee = _marquee;
            _marquee = false;
            if (wasMarquee) Render();
            int button = ButtonAt(e.Location);
            if (button == ButtonTranslate) ToggleTranslate();
            else if (button == ButtonLanguage) ShowLanguageMenu();
            else if (button == ButtonClose) Close();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverWord == -1 && _hoverButton == ButtonNone) return;
            _hoverWord = -1;
            _hoverButton = ButtonNone;
            Render();
        }

        // Клавиши приходят через глобальный хук (окно не активируется), но если фокус всё же у нас — работаем и здесь.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
            else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; SelectAll(); }
            else if (e.Control && e.KeyCode == Keys.C) { e.SuppressKeyPress = true; CopySelection(); }
            else if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ToggleTranslate(); }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_fadeTimer != null) { _fadeTimer.Stop(); _fadeTimer.Dispose(); _fadeTimer = null; }
            if (_noticeTimer != null) { _noticeTimer.Stop(); _noticeTimer.Dispose(); _noticeTimer = null; }
            if (_langMenu != null) { _langMenu.Dispose(); _langMenu = null; }
            DisposeLayout();
            base.OnClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_base != null) { _base.Dispose(); _base = null; }
                if (_layer != null) { _layer.Dispose(); _layer = null; }
                if (_crop != null) _crop.Dispose();
                _pillFont.Dispose();
                _glyphFont.Dispose();
                _typographic.Dispose();
                _measure.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
