using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ScreenTranslator
{
    // Тёмная минималистичная тема и небольшие самописные контролы.
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(0x1B, 0x1B, 0x1F);
        public static readonly Color Panel = Color.FromArgb(0x25, 0x25, 0x2A);
        public static readonly Color Border = Color.FromArgb(0x3A, 0x3A, 0x42);
        public static readonly Color Text = Color.FromArgb(0xF3, 0xF3, 0xF3);
        public static readonly Color Muted = Color.FromArgb(0x9E, 0x9E, 0xA8);
        public static readonly Color Accent = Color.FromArgb(0x5B, 0x9D, 0xFF);
        public static readonly Color BoxBg = Color.FromArgb(0x13, 0x13, 0x16);
        public static readonly Color Hover = Color.FromArgb(0x30, 0x30, 0x37);
        public static readonly Color Error = Color.FromArgb(0xFF, 0x7A, 0x7A);
        public static readonly Color Success = Color.FromArgb(0x5D, 0xD3, 0x9E);

        public const string GlyphCopy = "\uE8C8";
        public const string GlyphSettings = "\uE713";
        public const string GlyphClose = "\uE711";
        public const string GlyphRefresh = "\uE72C";
        public const string GlyphCheck = "\uE73E";

        private static string _glyphFont;

        public static string GlyphFont
        {
            get
            {
                if (_glyphFont != null) return _glyphFont;
                string[] preferred = { "Segoe Fluent Icons", "Segoe MDL2 Assets", "Segoe UI Symbol" };
                _glyphFont = "Segoe UI";
                foreach (string name in preferred)
                {
                    if (FontExists(name)) { _glyphFont = name; break; }
                }
                return _glyphFont;
            }
        }

        public static bool FontExists(string name)
        {
            try
            {
                using (var f = new Font(name, 10f)) return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static Font Ui(float size)
        {
            return new Font("Segoe UI", size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static Font UiBold(float size)
        {
            return new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Point);
        }

        public static Font Glyph(float size)
        {
            return new Font(GlyphFont, size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static void StyleMenu(ContextMenuStrip menu)
        {
            var renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            renderer.RoundedEdges = false;
            menu.Renderer = renderer;
            menu.ForeColor = Text;
            menu.BackColor = Panel;
            menu.ShowImageMargin = false;
            foreach (ToolStripItem item in menu.Items) item.ForeColor = Text;
        }

        public static void StyleComboBox(ComboBox box)
        {
            box.BackColor = BoxBg;
            box.ForeColor = Text;
            box.FlatStyle = FlatStyle.Flat;
            box.Font = Ui(9.75f);
            try
            {
                Native.SetWindowTheme(box.Handle, "DarkMode_CFD", null);
            }
            catch
            {
                // тема не критична
            }
        }

        public static void DarkWindowTheme(IntPtr handle)
        {
            try
            {
                Native.SetWindowTheme(handle, "DarkMode_Explorer", null);
            }
            catch
            {
                // тема не критична
            }
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Accent; } }
        public override Color MenuItemPressedGradientMiddle { get { return Theme.Accent; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Accent; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
        public override Color CheckBackground { get { return Theme.Accent; } }
        public override Color CheckSelectedBackground { get { return Theme.Accent; } }
        public override Color CheckPressedBackground { get { return Theme.Accent; } }
    }

    // Плоская кнопка: значок и/или текст, подсветка при наведении.
    internal class FlatButton : Control
    {
        private bool _hover;
        private bool _down;
        private bool _accent;
        private string _glyph;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, false);
            BackColor = Theme.Panel;
            Cursor = Cursors.Hand;
            Font = Theme.Ui(9f);
            Size = new Size(28, 28);
        }

        public string Glyph
        {
            get { return _glyph; }
            set { _glyph = value; Invalidate(); }
        }

        public bool Accent
        {
            get { return _accent; }
            set { _accent = value; Invalidate(); }
        }

        public void Flash(string text)
        {
            string original = Text;
            Text = text;
            Invalidate();
            var timer = new System.Windows.Forms.Timer { Interval = 1200 };
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                Text = original;
                Invalidate();
            };
            timer.Start();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color back = _accent ? Theme.Accent : _down ? Theme.Hover : _hover ? Theme.Hover : BackColor;
            using (var brush = new SolidBrush(back)) g.FillRectangle(brush, rect);
            if (!Enabled) return;
            Color fore = _accent ? Color.White : Theme.Text;
            bool hasGlyph = !string.IsNullOrEmpty(_glyph);
            bool hasText = !string.IsNullOrEmpty(Text);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (hasGlyph && hasText)
            {
                var glyphRect = new Rectangle(8, 0, Height, Height);
                var textRect = new Rectangle(8 + Height - 2, 0, Width - Height - 12, Height);
                TextRenderer.DrawText(g, _glyph, Theme.Glyph(10f), glyphRect, fore, flags);
                TextRenderer.DrawText(g, Text, Font, textRect, fore, flags | TextFormatFlags.Left);
            }
            else if (hasGlyph)
            {
                TextRenderer.DrawText(g, _glyph, Theme.Glyph(10f), rect, fore, flags);
            }
            else if (hasText)
            {
                TextRenderer.DrawText(g, Text, Font, rect, fore, flags | TextFormatFlags.EndEllipsis);
            }
        }
    }

    // Поле, которое «слушает» сочетание клавиш.
    internal sealed class HotkeyBox : Control
    {
        private bool _focused;

        public uint Modifiers { get; set; }
        public uint Key { get; set; }

        public HotkeyBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.BoxBg;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.75f);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public string Display
        {
            get { return Key == 0 ? "нажмите сочетание…" : Settings.HotkeyDisplay(Modifiers, Key); }
        }

        public void Clear()
        {
            Modifiers = 0;
            Key = 0;
            Invalidate();
        }

        public static uint ToWinModifiers(Keys keys)
        {
            uint m = 0;
            if ((keys & Keys.Alt) != 0) m |= Native.MOD_ALT;
            if ((keys & Keys.Control) != 0) m |= Native.MOD_CONTROL;
            if ((keys & Keys.Shift) != 0) m |= Native.MOD_SHIFT;
            return m;
        }

        private static bool IsModifier(Keys k)
        {
            return k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin ||
                   k == Keys.Shift || k == Keys.Control || k == Keys.Alt;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _focused = false; Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            e.SuppressKeyPress = true;
            Keys code = e.KeyCode;
            if (code == Keys.Escape || code == Keys.Back || code == Keys.Delete) { Clear(); return; }
            if (code == Keys.None || IsModifier(code)) return;
            Modifiers = ToWinModifiers(Control.ModifierKeys);
            Key = (uint)code;
            Invalidate();
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, ClientRectangle);
            using (var pen = new Pen(_focused ? Theme.Accent : Theme.Border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            Color color = Key == 0 ? Theme.Muted : Theme.Text;
            TextRenderer.DrawText(g, Display, Font, new Rectangle(8, 0, Width - 16, Height), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal static class ClipboardHelper
    {
        public static bool SetText(string text)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    Clipboard.SetText(text, TextDataFormat.UnicodeText);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(60); // буфер занят другим процессом — пробуем ещё раз
                }
                catch (Exception ex)
                {
                    Log.Error("clipboard", ex);
                    return false;
                }
            }
            return false;
        }
    }
}
