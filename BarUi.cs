// The parts of the Box window's title bar: the name and shortcut hints on the left, and rounded buttons.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class BarUi
{
    public static Color Warn { get { return Theme.Now.Light ? Color.FromArgb(150, 80, 0) : Color.FromArgb(255, 176, 32); } }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // A thin rule between groups of buttons.
    public static Control Rule(float scale)
    {
        var rule = new Control { Dock = DockStyle.Right, Width = (int)(17 * scale) };
        rule.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var pen = new Pen(Theme.Gdi(Theme.Now.Line))) e.Graphics.DrawLine(pen, rule.Width / 2, rule.Height / 4, rule.Width / 2, rule.Height * 3 / 4);
        };
        return rule;
    }
}

// A rounded button inside the title bar. Dot: a small status light before the words. Quiet: words only, no shape,
// for the status text. Strong: filled, for the one thing you would want to press now.
class Pill : Button
{
    public Color? Dot;
    public bool Quiet, Strong;
    bool over;
    readonly float scale;

    public Pill(float scale, int width)
    {
        this.scale = scale;
        Dock = DockStyle.Right; Width = (int)(width * scale); TabStop = false; Font = new Font("Segoe UI", 9);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    // Repaints only when something changed, so a timer can call it freely.
    public void Say(string words, Color colour, Color? dot, bool strong)
    {
        if (Text == words && ForeColor == colour && Dot == dot && Strong == strong) return;
        Text = words; ForeColor = colour; Dot = dot; Strong = strong; AccessibleName = words;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Gdi(Theme.Now.Bar));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var shape = new RectangleF(3 * scale, 7 * scale, Width - 6 * scale, Height - 14 * scale);
        if (!Quiet)
            using (var path = BarUi.Rounded(shape, 7 * scale))
            {
                using (var fill = new SolidBrush(Strong ? ForeColor : over ? Theme.Gdi(Theme.Now.Hover) : Theme.Gdi(Theme.Now.Bar))) g.FillPath(fill, path);
                using (var pen = new Pen(Strong ? ForeColor : Theme.Gdi(Theme.Now.Line))) g.DrawPath(pen, path);
            }
        var colour = Strong ? Theme.Gdi(Theme.Now.Bar) : ForeColor;
        var size = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding);
        int light = Dot == null ? 0 : (int)(14 * scale);
        int left = Quiet ? Width - size.Width - light - (int)(8 * scale) : Math.Max((int)(6 * scale), (Width - size.Width - light) / 2);
        if (Dot != null)
            using (var brush = new SolidBrush(Dot.Value)) g.FillEllipse(brush, left, Height / 2f - 3.5f * scale, 7 * scale, 7 * scale);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(left + light, 0, Width - left - light, Height), colour,
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

// "Box" and the two shortcuts worth knowing, each as a key cap and a few words. Whatever does not fit is left off.
class BarTitle : Control
{
    readonly Form form;
    readonly float scale;

    public BarTitle(Form form, float scale)
    {
        this.form = form; this.scale = scale;
        Dock = DockStyle.Fill;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        form.TextChanged += delegate { Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Gdi(Theme.Now.Bar));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags plain = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        int x = (int)(14 * scale);
        using (var brush = new SolidBrush(Theme.Gdi(Theme.Now.Accent)))
        using (var path = BarUi.Rounded(new RectangleF(x, Height / 2f - 7 * scale, 14 * scale, 14 * scale), 4 * scale)) g.FillPath(brush, path);
        x += (int)(22 * scale);
        using (var bold = new Font("Segoe UI Semibold", 10))
        {
            TextRenderer.DrawText(g, "Box", bold, new Rectangle(x, 0, Width, Height), Theme.Gdi(Theme.Now.Fore), plain);
            x += TextRenderer.MeasureText(g, "Box", bold, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(22 * scale);
        }
        bool held = form.Text.Contains("mouse kept inside");
        string[][] hints = { new[] { "Right Ctrl", held ? "frees the mouse" : "keeps the mouse in" }, new[] { "Ctrl+Alt+Esc", "leaves Box" }, new[] { "Ctrl+Alt+Enter", "full screen" } };
        using (var small = new Font("Segoe UI", 8.5f))
            foreach (var hint in hints)
            {
                int key = TextRenderer.MeasureText(g, hint[0], small, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(12 * scale);
                int words = TextRenderer.MeasureText(g, hint[1], small, Size.Empty, TextFormatFlags.NoPadding).Width;
                if (x + key + words + (int)(10 * scale) > Width) break;
                var cap = new RectangleF(x, Height / 2f - 10 * scale, key, 20 * scale);
                var colour = held && hint[0] == "Right Ctrl" ? BarUi.Warn : Theme.Gdi(Theme.Now.Dim);
                using (var pen = new Pen(held && hint[0] == "Right Ctrl" ? BarUi.Warn : Theme.Gdi(Theme.Now.Line)))
                using (var path = BarUi.Rounded(cap, 5 * scale)) g.DrawPath(pen, path);
                TextRenderer.DrawText(g, hint[0], small, Rectangle.Round(cap), colour, plain | TextFormatFlags.HorizontalCenter);
                x += key + (int)(6 * scale);
                TextRenderer.DrawText(g, hint[1], small, new Rectangle(x, 0, words + 2, Height), colour, plain);
                x += words + (int)(18 * scale);
            }
    }
}
