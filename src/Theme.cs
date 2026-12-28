using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace JumpIT
{
    // Cores, medidas e controles visuais compartilhados entre o app e o instalador.
    public static class Theme
    {
        public static readonly Color Back = Color.FromArgb(17, 19, 24);
        public static readonly Color Side = Color.FromArgb(12, 14, 18);
        public static readonly Color Card = Color.FromArgb(27, 31, 39);
        public static readonly Color Line = Color.FromArgb(46, 52, 64);
        public static readonly Color Text = Color.FromArgb(234, 237, 243);
        public static readonly Color Muted = Color.FromArgb(142, 151, 168);
        public static readonly Color Accent = Color.FromArgb(59, 130, 246);
        public static readonly Color Good = Color.FromArgb(52, 199, 123);
        public static readonly Color Warn = Color.FromArgb(240, 180, 41);
        public static readonly Color Bad = Color.FromArgb(239, 90, 90);

        private static float scale;
        public static int S(int value)
        {
            if (scale == 0)
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            return (int)Math.Round(value * scale);
        }

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", size, style);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            int d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var path = Round(r, radius))
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        public static void Border(Graphics g, Rectangle r, int radius, Color color, float width)
        {
            using (var path = Round(r, radius))
            using (var pen = new Pen(color, width)) g.DrawPath(pen, path);
        }

        public static void Write(Graphics g, string text, Font font, Color color, Rectangle r, TextFormatFlags flags = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g, text, font, r, color, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        public static void Logo(Graphics g, Rectangle r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = r.Width;
            using (var brush = new SolidBrush(Accent))
            using (var path = Round(r, Math.Max(2, r.Width / 4))) g.FillPath(brush, path);
            using (var pen = new Pen(Color.White, w * 0.09f))
            {
                var ring = new RectangleF(r.X + w * 0.2f, r.Y + w * 0.2f, w * 0.6f, w * 0.6f);
                g.DrawEllipse(pen, ring);
                float cx = r.X + w / 2f, cy = r.Y + w / 2f;
                g.DrawLine(pen, ring.Left, cy, ring.Right, cy);
                g.DrawLine(pen, cx, cy, cx, ring.Bottom);
            }
        }
    }

    public class FlatButton : Button
    {
        private bool hover;
        public bool Primary { get; set; }

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = Theme.Font(9.5f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            Size = new Size(Theme.S(150), Theme.S(38));
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Theme.Back : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Primary ? Theme.Accent : Theme.Line;
            if (!Enabled) fill = Theme.Card;
            else if (hover) fill = ControlPaint.Light(fill, 0.25f);
            Theme.Fill(g, r, Theme.S(8), fill);
            if (Focused && ShowFocusCues) Theme.Border(g, r, Theme.S(8), Theme.Text, 1f);
            Theme.Write(g, Text, Font, Enabled ? Color.White : Theme.Muted, r,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    // Cartão marcável: título, descrição e caixa de seleção.
    public class OptionCard : CheckBox
    {
        public string Detail { get; set; }

        public OptionCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Theme.Back : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            Theme.Fill(g, r, Theme.S(10), Theme.Card);
            Theme.Border(g, r, Theme.S(10), Checked ? Theme.Accent : Theme.Line, Checked || (Focused && ShowFocusCues) ? 2f : 1f);
            CheckMark(g, new Rectangle(Theme.S(16), Theme.S(18), Theme.S(20), Theme.S(20)), Checked);
            int x = Theme.S(50), w = Width - x - Theme.S(12);
            using (var title = Theme.Font(10.5f, FontStyle.Bold))
                Theme.Write(g, Text, title, Theme.Text, new Rectangle(x, Theme.S(15), w, Theme.S(24)));
            using (var detail = Theme.Font(9f))
                Theme.Write(g, Detail, detail, Theme.Muted, new Rectangle(x, Theme.S(40), w, Height - Theme.S(46)), TextFormatFlags.WordBreak);
        }

        public static void CheckMark(Graphics g, Rectangle box, bool on)
        {
            Theme.Fill(g, box, Theme.S(5), on ? Theme.Accent : Theme.Back);
            if (!on) { Theme.Border(g, box, Theme.S(5), Theme.Muted, 1f); return; }
            using (var pen = new Pen(Color.White, Theme.S(2)))
                g.DrawLines(pen, new[] {
                    new PointF(box.X + box.Width * 0.22f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.42f, box.Y + box.Height * 0.72f),
                    new PointF(box.X + box.Width * 0.78f, box.Y + box.Height * 0.30f) });
        }
    }

    public class StatusLine : Control
    {
        private Color dot = Theme.Muted;

        public StatusLine()
        {
            DoubleBuffered = true;
            Height = Theme.S(40);
            Font = Theme.Font(9f);
        }

        public void Set(string text, Color color)
        {
            if (Text == text && dot == color) return;
            Text = text; dot = color; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(dot))
                e.Graphics.FillEllipse(b, Theme.S(2), Height / 2 - Theme.S(5), Theme.S(10), Theme.S(10));
            Theme.Write(e.Graphics, Text, Font, Theme.Text, new Rectangle(Theme.S(20), 0, Width - Theme.S(20), Height),
                TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
    }
}
