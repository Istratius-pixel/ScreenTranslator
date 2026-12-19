using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ScreenTranslator
{
    // Оверлей на весь экран с «замороженным» снимком: выделенная область остаётся яркой, остальное затемнено.
    // Рисуется через UpdateLayeredWindow, поэтому у выделения настоящая «прорезь» без прозрачности окну.
    internal sealed class SelectionForm : Form
    {
        private readonly Bitmap _shot;
        private readonly Bitmap _dim;
        private readonly Bitmap _layer;
        private readonly Font _labelFont;
        private Point _start;
        private Rectangle _selection;
        private IntPtr _hdcScreen = IntPtr.Zero;
        private IntPtr _hdcMem = IntPtr.Zero;

        public SelectionForm(Bitmap shot, Point start, Point current)
        {
            _shot = shot;
            _start = start;
            _selection = MakeSelection(start, current);
            _dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_dim))
            {
                g.DrawImageUnscaled(shot, 0, 0);
                using (var brush = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(brush, 0, 0, _dim.Width, _dim.Height);
            }
            _layer = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            _labelFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        private static Rectangle MakeSelection(Point a, Point b)
        {
            int left = Math.Min(a.X, b.X);
            int top = Math.Min(a.Y, b.Y);
            return new Rectangle(left, top, Math.Max(a.X, b.X) - left, Math.Max(a.Y, b.Y) - top);
        }

        public Bitmap Screenshot
        {
            get { return _shot; }
        }

        public Rectangle Selection
        {
            get { return _selection; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _hdcScreen = Native.GetDC(IntPtr.Zero);
            _hdcMem = Native.CreateCompatibleDC(_hdcScreen);
            Render();
            Native.RaiseTopMost(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_hdcMem != IntPtr.Zero) { Native.DeleteDC(_hdcMem); _hdcMem = IntPtr.Zero; }
            if (_hdcScreen != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _hdcScreen); _hdcScreen = IntPtr.Zero; }
            base.OnHandleDestroyed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // содержимое рисует UpdateLayeredWindow
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _dim.Dispose();
                _layer.Dispose();
                _shot.Dispose();
                _labelFont.Dispose();
            }
            base.Dispose(disposing);
        }

        public void BeginSelection(Point screenPoint)
        {
            _start = screenPoint;
            Rectangle next = new Rectangle(screenPoint, Size.Empty);
            if (next == _selection) return;
            _selection = next;
            Render();
        }

        public void UpdateSelection(Point screenPoint)
        {
            Rectangle next = MakeSelection(_start, screenPoint);
            if (next == _selection) return;
            _selection = next;
            Render();
        }

        private void Render()
        {
            if (!IsHandleCreated || _hdcMem == IntPtr.Zero) return;
            Rectangle vs = SystemInformation.VirtualScreen;
            var local = new Rectangle(_selection.X - vs.Left, _selection.Y - vs.Top, _selection.Width, _selection.Height);

            using (var g = Graphics.FromImage(_layer))
            {
                g.DrawImageUnscaled(_dim, 0, 0);
                if (local.Width > 0 || local.Height > 0)
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    g.DrawImage(_shot, local, local, GraphicsUnit.Pixel);
                    using (var pen = new Pen(Color.FromArgb(0xFF, 0x1E, 0x90, 0xFF), 2)) g.DrawRectangle(pen, local);
                    DrawSizeLabel(g, local);
                }
            }

            IntPtr hBitmap = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                hBitmap = _layer.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(_hdcMem, hBitmap);
                var topLeft = new Native.POINT(vs.Left, vs.Top);
                var size = new Native.SIZE(_layer.Width, _layer.Height);
                var source = new Native.POINT(0, 0);
                var blend = new Native.BLENDFUNCTION
                {
                    BlendOp = Native.AC_SRC_OVER,
                    SourceConstantAlpha = 255,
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

        private void DrawSizeLabel(Graphics g, Rectangle selection)
        {
            string text = string.Format("{0} × {1}", selection.Width, selection.Height);
            SizeF size = g.MeasureString(text, _labelFont);
            int w = (int)Math.Ceiling(size.Width) + 12;
            int h = (int)Math.Ceiling(size.Height) + 6;
            int x = selection.Right - w;
            int y = selection.Bottom + 6;
            if (y + h > _layer.Height) y = selection.Top - h - 6;
            if (y < 0) y = selection.Top + 4;
            if (x < 0) x = 0;
            var box = new Rectangle(x, y, w, h);
            using (var back = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillRectangle(back, box);
            using (var fore = new SolidBrush(Color.FromArgb(255, 0x1E, 0x90, 0xFF))) g.DrawString(text, _labelFont, fore, box.Left + 6, box.Top + 3);
        }
    }
}
