using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace JumpIT
{
    // Um controle com seus eixos e botões ao vivo. No Cliente pode ser marcado; no Host é só leitura.
    public class DeviceCard : Control
    {
        private static readonly string[] AxisNames = { "X", "Y", "Z", "R", "U", "V" };

        private readonly bool selectable;
        private DeviceState state = new DeviceState();
        private bool selected;

        public JoystickInfo Info { get; private set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Badge { get; private set; }
        public int ButtonCount { get; set; }
        public bool[] ShownAxes { get; private set; }
        public event EventHandler SelectedChanged;

        public DeviceCard(JoystickInfo info, bool selectable)
        {
            Info = info;
            this.selectable = selectable;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, selectable);
            TabStop = selectable;
            Height = Theme.S(122);
            Margin = new Padding(0, 0, 0, Theme.S(10));
            ShownAxes = new[] { true, true, true, true, true, true };
            ButtonCount = 32;
            if (selectable) Cursor = Cursors.Hand;
        }

        public bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        public void SetBadge(string badge)
        {
            if (Badge != badge) { Badge = badge; Invalidate(); }
        }

        public void SetState(DeviceState s)
        {
            bool same = s.Buttons == state.Buttons && s.Pov == state.Pov;
            for (int i = 0; same && i < 6; i++) same = s.Axes[i] == state.Axes[i];
            if (same) return;
            state = s;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (selectable && Enabled) { Focus(); Selected = !Selected; }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (selectable && e.KeyCode == Keys.Space) Selected = !Selected;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Theme.Back : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            Theme.Fill(g, r, Theme.S(10), Theme.Card);
            Theme.Border(g, r, Theme.S(10), selected ? Theme.Accent : (Focused ? Theme.Muted : Theme.Line), selected ? 2f : 1f);

            int x = Theme.S(16);
            if (selectable)
            {
                OptionCard.CheckMark(g, new Rectangle(x, Theme.S(17), Theme.S(20), Theme.S(20)), selected);
                x += Theme.S(32);
            }
            int badgeWidth = Theme.S(72);
            using (var title = Theme.Font(10.5f, FontStyle.Bold))
                Theme.Write(g, Title, title, Theme.Text, new Rectangle(x, Theme.S(10), Width - x - badgeWidth - Theme.S(20), Theme.S(22)));
            using (var small = Theme.Font(8.5f))
                Theme.Write(g, Subtitle, small, Theme.Muted, new Rectangle(x, Theme.S(32), Width - x - badgeWidth - Theme.S(20), Theme.S(18)));
            if (!string.IsNullOrEmpty(Badge))
            {
                var b = new Rectangle(Width - badgeWidth - Theme.S(14), Theme.S(14), badgeWidth, Theme.S(24));
                Theme.Fill(g, b, Theme.S(12), Theme.Accent);
                using (var font = Theme.Font(8.5f, FontStyle.Bold))
                    Theme.Write(g, Badge, font, Color.White, b, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            PaintAxes(g);
            PaintButtons(g);
        }

        private void PaintAxes(Graphics g)
        {
            int left = Theme.S(16), top = Theme.S(60), column = (Width - left * 2) / 3;
            int shown = 0;
            using (var font = Theme.Font(8f))
                for (int i = 0; i < 6; i++)
                {
                    if (!ShownAxes[i]) continue;
                    int x = left + (shown % 3) * column, y = top + (shown / 3) * Theme.S(15);
                    Theme.Write(g, AxisNames[i], font, Theme.Muted, new Rectangle(x, y - Theme.S(3), Theme.S(16), Theme.S(16)));
                    var bar = new Rectangle(x + Theme.S(18), y + Theme.S(2), column - Theme.S(34), Theme.S(6));
                    Theme.Fill(g, bar, Theme.S(3), Theme.Back);
                    int w = bar.Width * state.Axes[i] / 65535;
                    if (w >= Theme.S(6)) Theme.Fill(g, new Rectangle(bar.X, bar.Y, w, bar.Height), Theme.S(3), Theme.Accent);
                    shown++;
                }
        }

        private void PaintButtons(Graphics g)
        {
            int count = Math.Min(32, Math.Max(0, ButtonCount));
            if (count == 0) return;
            int left = Theme.S(16), top = Height - Theme.S(26);
            int step = Math.Min(Theme.S(18), (Width - left * 2) / count);
            int size = Math.Max(3, step - Theme.S(3));
            using (var font = Theme.Font(6.5f))
                for (int i = 0; i < count; i++)
                {
                    bool on = (state.Buttons & (1u << i)) != 0;
                    var box = new Rectangle(left + i * step, top, size, size);
                    Theme.Fill(g, box, Math.Max(1, size / 4), on ? Theme.Good : Theme.Back);
                    if (size >= Theme.S(14))
                        Theme.Write(g, (i + 1).ToString(), font, on ? Color.Black : Theme.Muted, box,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
        }
    }
}
