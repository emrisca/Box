// The agent's cursor: what it is about to do, drawn on the Box desktop. The pointer sweeps to each target on a
// gentle curve, the control gets a glowing outline, clicks press and ripple, and a small label says what is
// happening. Clicks pass straight through it, and it is taken off the screen while a picture is made for the agent.
// The pointer's shape is "mouse-pointer-2" from Lucide (ISC licence, see THIRD-PARTY.md).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Media = System.Windows.Media;

static class Pointer
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point to, ref Size size, IntPtr from, ref Point at, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point at);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    class Glass : Form
    {
        public Glass() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; }
        protected override bool ShowWithoutActivation { get { return true; } }
        // layered, click-through, not in Alt+Tab, never focused, on top
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8; return p; } }

        public void Draw(Bitmap picture, Point where, byte alpha)
        {
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bitmap);
            var size = picture.Size; var zero = Point.Empty;
            var blend = new Blend { Alpha = alpha, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref where, ref size, memory, ref zero, 0, ref blend, 2);
            SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(IntPtr.Zero, screen);
            ShowWindow(Handle, 4);   // shown, not activated
        }
    }

    public static bool On = true, Brisk;   // Brisk: a step inside a batch
    static Glass arrow, frame;
    static float scale = 1;
    static string words = "";
    static Point tip;
    static Rectangle outline;
    static readonly Stopwatch sinceClick = new Stopwatch(), sinceUse = new Stopwatch(), shown = new Stopwatch();
    static bool hidden;

    // While the agent is in control the ordinary arrow is blank, so only its pointer shows (and your own mouse is
    // invisible over Box until you click to take over). This lasts for the sign-in session only; no setting changes.
    [DllImport("user32.dll")] static extern IntPtr CreateCursor(IntPtr instance, int x, int y, int width, int height, byte[] and, byte[] xor);
    [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cursor, int which);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, IntPtr value, int flags);
    static volatile bool blank;

    static void HideArrow()
    {
        if (blank) return;
        blank = true;
        var and = new byte[128]; var xor = new byte[128];
        for (int i = 0; i < and.Length; i++) and[i] = 0xFF;
        // arrow, text, wait, cross, up, the resize arrows, no, hand, starting, help
        foreach (int which in new[] { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 })
            SetSystemCursor(CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, xor), which);
    }

    public static void RestoreArrow() { blank = false; SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); }   // reload the user's cursors

    // You took over, or the agent is gone: give the arrow back and take the agent's pointer off the screen now.
    public static void Release()
    {
        RestoreArrow();
        if (arrow == null) return;
        On_(delegate { sinceUse.Reset(); shown.Reset(); outline = Rectangle.Empty; ShowWindow(arrow.Handle, 0); ShowWindow(frame.Handle, 0); });
    }

    static int Px(int v) { return (int)(v * scale); }

    static void Ready()
    {
        if (arrow != null) return;
        var ready = new ManualResetEvent(false);
        var thread = new Thread(delegate()
        {
            arrow = new Glass(); frame = new Glass();
            var made = arrow.Handle; made = frame.Handle;
            using (var g = arrow.CreateGraphics()) scale = g.DpiX / 96;
            var timer = new System.Windows.Forms.Timer { Interval = 15 };
            timer.Tick += delegate
            {
                if (hidden || !sinceUse.IsRunning) return;
                double idle = sinceUse.Elapsed.TotalSeconds;
                if (idle > 6.4) { RestoreArrow(); sinceUse.Reset(); shown.Reset(); outline = Rectangle.Empty; ShowWindow(arrow.Handle, 0); ShowWindow(frame.Handle, 0); return; }
                bool clicking = sinceClick.IsRunning;
                if (clicking && sinceClick.ElapsedMilliseconds > 500) sinceClick.Reset();
                if (clicking || shown.ElapsedMilliseconds < 220 || idle > 6) { Paint(); Frame(); }   // something is moving or fading
            };
            timer.Start();
            ready.Set();
            Application.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.WaitOne(3000);
    }

    static void On_(Action what) { if (arrow != null) arrow.Invoke(what); }

    // Faded in when it appears and out when the agent has been quiet.
    static byte Alpha()
    {
        double up = Math.Min(1, shown.ElapsedMilliseconds / 200.0), down = Math.Max(0, Math.Min(1, (6.4 - sinceUse.Elapsed.TotalSeconds) / 0.4));
        return (byte)(255 * up * down);
    }

    static readonly Color Accent = Color.FromArgb(0xEE, 0x82, 0x41);
    static PointF[] shape;   // Lucide's rounded pointer, as a polygon with its tip at 0,0

    static PointF[] Shape()
    {
        if (shape != null) return shape;
        var flat = Media.Geometry.Parse("M13.97 15.76a3 3 0 0 1 1.8-1.8l5.71-2.08a1 1 0 0 0-.1-1.8l-17-7a1 1 0 0 0-1.3 1.3l7 17a1 1 0 0 0 1.86-.04z")
            .GetFlattenedPathGeometry(0.02, System.Windows.Media.ToleranceType.Absolute);
        var points = new System.Collections.Generic.List<PointF>();
        foreach (var figure in flat.Figures)
        {
            points.Add(new PointF((float)figure.StartPoint.X, (float)figure.StartPoint.Y));
            foreach (var segment in figure.Segments)
            {
                var line = segment as Media.LineSegment; var many = segment as Media.PolyLineSegment;
                if (line != null) points.Add(new PointF((float)line.Point.X, (float)line.Point.Y));
                if (many != null) foreach (var p in many.Points) points.Add(new PointF((float)p.X, (float)p.Y));
            }
        }
        const float size = 1.2f, corner = 2.9f;   // corner: where the tip is on Lucide's 24 unit sheet
        shape = points.ConvertAll(p => new PointF((p.X - corner) * size, (p.Y - corner) * size)).ToArray();
        return shape;
    }

    static GraphicsPath Rounded(RectangleF box, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        path.AddArc(box.X, box.Y, d, d, 180, 90); path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90); path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // The tip sits at (x,y) inside a 400 by 180 sheet. Near the right or bottom edge it sits further along the
    // sheet, so that the label can go to the other side and stay on screen.
    static void Paint()
    {
        var screen = Agent.Desktop_();
        bool left = tip.X > screen.Right - Px(300), above = tip.Y > screen.Bottom - Px(100);
        float x = left ? 360 : 40, y = above ? 110 : 40;
        using (var picture = new Bitmap(Px(400), Px(180), PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            float press = 1;
            if (sinceClick.IsRunning)
            {
                float t = Math.Min(1, sinceClick.ElapsedMilliseconds / 500f), eased = 1 - (float)Math.Pow(1 - t, 3), r = 4 + 24 * eased;
                using (var wash = new SolidBrush(Color.FromArgb((int)(70 * (1 - t)), Accent))) g.FillEllipse(wash, x - r, y - r, 2 * r, 2 * r);
                using (var ring = new Pen(Color.FromArgb((int)(200 * (1 - t)), Accent), 1.5f)) g.DrawEllipse(ring, x - r, y - r, 2 * r, 2 * r);
                if (t < 0.4f) press = 1 - 0.16f * (float)Math.Sin(Math.PI * t / 0.4f);   // a quick dip, as if pressed
            }
            if (words != "")
                using (var font = new Font("Segoe UI Semibold", 12, GraphicsUnit.Pixel))
                using (var format = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    float wide = Math.Min(280, g.MeasureString(words, font, 2000, format).Width), w = wide + 36, h = 28;
                    var box = new RectangleF(left ? x - w + 4 : x + 16, above ? y - h - 12 : y + 24, w, h);
                    for (int i = 4; i > 0; i--)
                        using (var path = Rounded(new RectangleF(box.X - i, box.Y - i + 2, box.Width + 2 * i, box.Height + 2 * i), 14 + i))
                        using (var soft = new SolidBrush(Color.FromArgb(14, 0, 0, 0))) g.FillPath(soft, path);
                    using (var path = Rounded(box, 14))
                    {
                        using (var back = new SolidBrush(Color.FromArgb(242, 30, 28, 25))) g.FillPath(back, path);
                        using (var edge = new Pen(Color.FromArgb(40, 255, 255, 255), 1)) g.DrawPath(edge, path);
                    }
                    using (var dot = new SolidBrush(Accent)) g.FillEllipse(dot, box.X + 11, box.Y + h / 2 - 3.5f, 7, 7);
                    g.DrawString(words, font, Brushes.White, new RectangleF(box.X + 25, box.Y + (h - font.GetHeight(g) / scale) / 2, wide + 2, 20), format);
                }
            var points = Array.ConvertAll(Shape(), p => new PointF(x + p.X * press, y + p.Y * press));
            for (int i = 3; i > 0; i--)   // a soft shadow under the pointer
                using (var soft = new Pen(Color.FromArgb(22, 0, 0, 0), i * 2.5f) { LineJoin = LineJoin.Round })
                    g.DrawPolygon(soft, Array.ConvertAll(points, p => new PointF(p.X + 1, p.Y + 2.5f)));
            using (var edge = new Pen(Color.White, 3.6f) { LineJoin = LineJoin.Round }) g.DrawPolygon(edge, points);
            using (var fill = new SolidBrush(Accent)) g.FillPolygon(fill, points);
            arrow.Draw(picture, new Point(tip.X - Px((int)x), tip.Y - Px((int)y)), Alpha());
        }
    }

    // A rounded ring with a soft glow around the control that is about to be used.
    static void Frame()
    {
        if (outline.Width < 4 || outline.Height < 4 || outline.Width > 1400 || outline.Height > 500) { ShowWindow(frame.Handle, 0); return; }
        var around = Rectangle.Inflate(outline, Px(12), Px(12));
        using (var picture = new Bitmap(around.Width, around.Height, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var inner = new RectangleF(Px(9), Px(9), around.Width - Px(18), around.Height - Px(18));
            foreach (int wide in new[] { 12, 8, 5 })
                using (var path = Rounded(inner, Px(8)))
                using (var glow = new Pen(Color.FromArgb(24, Accent), Px(wide))) g.DrawPath(glow, path);
            using (var path = Rounded(inner, Px(8)))
            using (var ring = new Pen(Accent, Math.Max(1.5f, 1.6f * scale))) g.DrawPath(ring, path);
            frame.Draw(picture, around.Location, Alpha());
        }
    }

    static string Short(string text) { text = text.Replace('\r', ' ').Replace('\n', ' '); return text.Length > 60 ? text.Substring(0, 57) + "..." : text; }

    static void Wake() { if (!sinceUse.IsRunning) shown.Restart(); sinceUse.Restart(); HideArrow(); }

    // Moves the real mouse and the drawn pointer together: a slight arc, easing in and out, longer for longer trips.
    public static void Glide(Point to, string caption, Rectangle around, Action<Point> carry = null)
    {
        if (!On) { SetCursorPos(to.X, to.Y); if (carry != null) carry(to); return; }
        Ready();
        Point from; GetCursorPos(out from);
        double dx = to.X - from.X, dy = to.Y - from.Y, far = Math.Sqrt(dx * dx + dy * dy);
        double bend = Math.Min(Px(60), far * 0.12), lasts = far < 4 ? 0 : Math.Min(Brisk ? 110 : 180, 50 + far * 0.14);
        double mx = from.X + dx / 2 + (far < 1 ? 0 : dy / far * bend), my = from.Y + dy / 2 - (far < 1 ? 0 : dx / far * bend);
        words = Short(caption); outline = Rectangle.Empty; Wake();
        On_(delegate { Frame(); });
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < lasts)
        {
            double t = clock.ElapsedMilliseconds / lasts, e = t * t * t * (t * (t * 6 - 15) + 10), u = 1 - e;
            tip = new Point((int)(u * u * from.X + 2 * u * e * mx + e * e * to.X), (int)(u * u * from.Y + 2 * u * e * my + e * e * to.Y));
            SetCursorPos(tip.X, tip.Y);
            if (carry != null) carry(tip);
            On_(Paint);
            Thread.Sleep(8);
        }
        tip = to; SetCursorPos(to.X, to.Y); if (carry != null) carry(to); outline = around; Wake();
        On_(delegate { Paint(); Frame(); });
        if (far >= 4) Thread.Sleep(10);   // a beat on the target before acting
    }

    // A caption where the mouse already is, for typing and key presses.
    public static void Say(string caption)
    {
        if (!On) return;
        Ready();
        GetCursorPos(out tip);
        words = Short(caption); outline = Rectangle.Empty; Wake();
        On_(delegate { Frame(); Paint(); });
    }

    // Where our own click ripple is still animating, so that waiting for a still screen can look past it.
    public static Rectangle Rippling
    {
        get { return On && sinceClick.IsRunning ? new Rectangle(tip.X - Px(34), tip.Y - Px(34), Px(68), Px(68)) : Rectangle.Empty; }
    }

    public static void Clicked() { if (On && arrow != null) { sinceClick.Restart(); Wake(); } }

    // Off the screen for as long as the returned object lives, so pictures and look-ups see what is underneath.
    public static IDisposable Aside()
    {
        if (arrow == null || !sinceUse.IsRunning) return new Back(false);
        hidden = true;
        On_(delegate { ShowWindow(arrow.Handle, 0); ShowWindow(frame.Handle, 0); });
        DwmFlush(); Thread.Sleep(40);
        return new Back(true);
    }

    class Back : IDisposable
    {
        readonly bool was;
        public Back(bool was) { this.was = was; }
        public void Dispose()
        {
            if (!was) return;
            hidden = false;
            On_(delegate { Paint(); Frame(); });
        }
    }
}
