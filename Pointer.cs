// The agent's cursor: what it is about to do, drawn on the Box desktop. The arrow glides to each target, the
// control gets an outline, clicks ripple and a caption says what is happening. Clicks pass straight through it,
// and it is taken off the screen while a picture is made for the agent.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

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

        public void Draw(Bitmap picture, Point where)
        {
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bitmap);
            var size = picture.Size; var zero = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref where, ref size, memory, ref zero, 0, ref blend, 2);
            SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(IntPtr.Zero, screen);
            ShowWindow(Handle, 4);   // shown, not activated
        }
    }

    public static bool On = true;
    static Glass arrow, frame;
    static float scale = 1;
    static string words = "";
    static Point tip;
    static Rectangle outline;
    static readonly Stopwatch sinceClick = new Stopwatch(), sinceUse = new Stopwatch();
    static bool hidden;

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
            var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += delegate
            {
                if (hidden || !sinceUse.IsRunning) return;
                if (sinceUse.Elapsed.TotalSeconds > 6) { sinceUse.Reset(); outline = Rectangle.Empty; ShowWindow(arrow.Handle, 0); ShowWindow(frame.Handle, 0); }
                else if (sinceClick.IsRunning)
                {
                    if (sinceClick.ElapsedMilliseconds > 450) sinceClick.Reset();
                    Paint();
                }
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

    // The arrow's tip sits at (30,30) of its window, which leaves room for the ripple around it.
    static void Paint()
    {
        using (var picture = new Bitmap(Px(420), Px(110), PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            var orange = Color.FromArgb(0xEE, 0x82, 0x41);
            if (sinceClick.IsRunning)
            {
                float t = Math.Min(1, sinceClick.ElapsedMilliseconds / 450f), r = 6 + 22 * t;
                using (var ring = new Pen(Color.FromArgb((int)(230 * (1 - t)), orange), 3)) g.DrawEllipse(ring, 30 - r, 30 - r, 2 * r, 2 * r);
            }
            PointF[] shape = { new PointF(30, 30), new PointF(30, 54), new PointF(36, 48), new PointF(40, 57), new PointF(45, 55), new PointF(41, 46), new PointF(49, 46) };
            using (var fill = new SolidBrush(orange)) g.FillPolygon(fill, shape);
            using (var edge = new Pen(Color.White, 1.6f) { LineJoin = LineJoin.Round }) g.DrawPolygon(edge, shape);
            if (words != "")
                using (var font = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
                {
                    var size = g.MeasureString(words, font, 340);
                    var box = new RectangleF(48, 58, size.Width + 14, Math.Min(size.Height, 34) + 8);
                    using (var path = new GraphicsPath())
                    {
                        path.AddArc(box.X, box.Y, 12, 12, 180, 90); path.AddArc(box.Right - 12, box.Y, 12, 12, 270, 90);
                        path.AddArc(box.Right - 12, box.Bottom - 12, 12, 12, 0, 90); path.AddArc(box.X, box.Bottom - 12, 12, 12, 90, 90); path.CloseFigure();
                        using (var back = new SolidBrush(Color.FromArgb(235, 30, 28, 25))) g.FillPath(back, path);
                        using (var line = new Pen(orange, 1)) g.DrawPath(line, path);
                    }
                    g.DrawString(words, font, Brushes.White, new RectangleF(box.X + 7, box.Y + 4, box.Width - 10, box.Height - 6));
                }
            arrow.Draw(picture, new Point(tip.X - Px(30), tip.Y - Px(30)));
        }
    }

    static void Frame()
    {
        if (outline.Width < 4 || outline.Height < 4 || outline.Width > 1400 || outline.Height > 500) { ShowWindow(frame.Handle, 0); return; }
        var around = Rectangle.Inflate(outline, Px(4), Px(4));
        using (var picture = new Bitmap(around.Width, around.Height, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(picture))
        using (var pen = new Pen(Color.FromArgb(230, 0xEE, 0x82, 0x41), Px(2)))
        {
            g.DrawRectangle(pen, Px(1), Px(1), around.Width - Px(2) - 1, around.Height - Px(2) - 1);
            frame.Draw(picture, around.Location);
        }
    }

    static string Short(string text) { return text.Length > 90 ? text.Substring(0, 87) + "..." : text; }

    // Moves the real mouse and the drawn arrow together to a point, about a quarter of a second.
    public static void Glide(Point to, string caption, Rectangle around)
    {
        if (!On) { SetCursorPos(to.X, to.Y); return; }
        Ready();
        Point from; GetCursorPos(out from);
        words = Short(caption); outline = around; sinceUse.Restart();
        On_(delegate { Frame(); });
        for (int i = 1; i <= 16; i++)
        {
            double t = i / 16.0, eased = 1 - Math.Pow(1 - t, 3);
            tip = new Point((int)(from.X + (to.X - from.X) * eased), (int)(from.Y + (to.Y - from.Y) * eased));
            SetCursorPos(tip.X, tip.Y);
            On_(Paint);
            Thread.Sleep(15);
        }
        SetCursorPos(to.X, to.Y);
    }

    // A caption where the mouse already is, for typing and key presses.
    public static void Say(string caption)
    {
        if (!On) return;
        Ready();
        GetCursorPos(out tip);
        words = Short(caption); outline = Rectangle.Empty; sinceUse.Restart();
        On_(delegate { Frame(); Paint(); });
    }

    public static void Clicked() { if (On && arrow != null) { sinceClick.Restart(); sinceUse.Restart(); } }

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
