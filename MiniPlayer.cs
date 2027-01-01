// The mini player: a small live picture of Box on your desktop while Box is out of sight, with what the agent
// is doing and the buttons you would reach for. Drag to move it, drag its top left corner (or use the wheel) to
// resize, click the picture to bring Box back. It never takes the focus from what you are doing.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class MiniPlayer : Form
{
    public Action Open, Take, Stop, Dismiss;
    readonly Func<byte[]> look;
    readonly Timer timer = new Timer { Interval = 250 };
    readonly float scale;
    volatile bool asking;
    DateTime asked = DateTime.MinValue;
    Bitmap picture;

    string words = "Agent ready";
    Color dot = Color.Gray;
    bool paused, stopped, busy;

    int wide, right, bottom;   // the width, and where the bottom right corner sits: that corner stays put
    int over = -1;             // the button under the pointer
    Point from; Rectangle was; int drag;   // 0 none, 1 pressed, 2 moving, 3 resizing

    public MiniPlayer(Form box, Func<byte[]> look)
    {
        this.look = look;
        using (var g = box.CreateGraphics()) scale = g.DpiX / 96;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        var work = Screen.PrimaryScreen.WorkingArea;
        wide = Px(420); right = work.Right - Px(16); bottom = work.Bottom - Px(16);
        var kept = Extras.MiniPlace.Split(',');
        int w, r, b;
        if (kept.Length == 3 && int.TryParse(kept[0], out w) && int.TryParse(kept[1], out r) && int.TryParse(kept[2], out b)) { wide = w; right = r; bottom = b; }
        Fit();
        timer.Tick += delegate { Ask(); };
        timer.Start();
        Ask();
    }

    int Px(int v) { return (int)Math.Round(v * scale); }
    int Foot { get { return Px(40); } }

    // The window takes the shape of the Box desktop, so there are never empty bars beside the picture.
    void Fit()
    {
        var work = Screen.FromPoint(new Point(right - 1, bottom - 1)).WorkingArea;
        double shape = picture == null ? 9.0 / 16 : (double)picture.Height / picture.Width;
        int w = Math.Max(Px(320), Math.Min(wide, work.Width / 2));
        int tall = (int)Math.Round(w * shape), most = work.Height * 3 / 5;
        if (tall > most) { tall = most; w = Math.Max(Px(320), (int)Math.Round(tall / shape)); }
        int x = Math.Max(work.Left, Math.Min(right - w, work.Right - w));
        int y = Math.Max(work.Top, Math.Min(bottom - tall - Foot, work.Bottom - tall - Foot));
        Bounds = new Rectangle(x, y, w, tall + Foot);
    }

    // Often while the agent works, seldom while nothing happens.
    void Ask()
    {
        if (asking || (DateTime.Now - asked).TotalMilliseconds < (busy ? 400 : 1500)) return;
        asking = true; asked = DateTime.Now;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                var png = look();
                if (png != null && !IsDisposed) BeginInvoke(new Action(delegate { Show(png); }));
            }
            catch (InvalidOperationException) { }   // closed while we were asking
            finally { asking = false; }
        });
    }

    public void Show(byte[] png)
    {
        Bitmap next;
        using (var stream = new MemoryStream(png))
        using (var read = Image.FromStream(stream)) next = new Bitmap(read);
        bool reshaped = picture == null || Math.Abs((double)picture.Height / picture.Width - (double)next.Height / next.Width) > 0.005;
        if (picture != null) picture.Dispose();
        picture = next;
        if (reshaped && drag == 0) Fit();
        Invalidate();
    }

    public void Say(string text, Color light, bool isPaused, bool isStopped, bool isBusy)
    {
        if (words == text && dot == light && paused == isPaused && stopped == isStopped && busy == isBusy) return;
        words = text; dot = light; paused = isPaused; stopped = isStopped; busy = isBusy;
        Invalidate();
    }

    // Take over or Hand back, Stop or Allow, close; from the right.
    Rectangle Button(int i)
    {
        int y = ClientSize.Height - Foot + Px(6), high = Foot - Px(12);
        var close = new Rectangle(ClientSize.Width - Px(36), y, Px(28), high);
        var stop = new Rectangle(close.Left - Px(60), y, Px(54), high);
        var take = new Rectangle(stop.Left - Px(90), y, Px(84), high);
        return i == 0 ? take : i == 1 ? stop : close;
    }

    int At(Point p) { for (int i = 0; i < 3; i++) if (Button(i).Contains(p)) return i; return -1; }
    bool Corner(Point p) { return p.X < Px(18) && p.Y < Px(18); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var theme = Theme.Now;
        g.Clear(Theme.Gdi(theme.Bar));
        var view = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height - Foot);
        if (picture != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(picture, view);
        }
        else TextRenderer.DrawText(g, "Waiting for a picture...", Font, view, Theme.Gdi(theme.Dim), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var line = new Pen(busy ? Theme.Gdi(theme.Accent) : Theme.Gdi(theme.Line), busy ? Px(2) : 1))
            g.DrawLine(line, 0, view.Bottom, view.Width, view.Bottom);
        using (var brush = new SolidBrush(dot)) g.FillEllipse(brush, Px(12), view.Bottom + Foot / 2 - Px(4), Px(8), Px(8));
        using (var font = new Font("Segoe UI", 9))
        {
            var room = new Rectangle(Px(26), view.Bottom, Button(0).Left - Px(32), Foot);
            TextRenderer.DrawText(g, words, font, room, Theme.Gdi(theme.Fore), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var names = new[] { paused ? "Hand back" : "Take over", stopped ? "Allow" : "Stop", "\u2715" };
            for (int i = 0; i < 3; i++)
            {
                var r = Button(i);
                bool strong = (i == 0 && paused) || (i == 1 && stopped);
                using (var path = BarUi.Rounded(r, 7 * scale))
                {
                    using (var fill = new SolidBrush(strong ? BarUi.Warn : over == i ? Theme.Gdi(theme.Hover) : Theme.Gdi(theme.Bar))) g.FillPath(fill, path);
                    if (i < 2) using (var pen = new Pen(strong ? BarUi.Warn : Theme.Gdi(theme.Line))) g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, names[i], font, r, strong ? Theme.Gdi(theme.Bar) : Theme.Gdi(i == 2 ? theme.Dim : theme.Fore),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        // The resize corner, shown while the pointer is over the window.
        if (ClientRectangle.Contains(PointToClient(Cursor.Position)))
            foreach (var pen in new[] { new Pen(Color.FromArgb(160, 0, 0, 0), 4 * scale), new Pen(Color.White, 1.6f * scale) })
                using (pen) g.DrawLines(pen, new[] { new Point(Px(5), Px(14)), new Point(Px(5), Px(5)), new Point(Px(14), Px(5)) });
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || At(e.Location) >= 0) return;
        from = PointToScreen(e.Location); was = Bounds; drag = Corner(e.Location) ? 3 : 1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var now = PointToScreen(e.Location);
        int dx = now.X - from.X, dy = now.Y - from.Y;
        if (drag == 1 && Math.Abs(dx) + Math.Abs(dy) > Px(5)) drag = 2;
        if (drag == 2) { Location = new Point(was.X + dx, was.Y + dy); right = Right; bottom = Bottom; }
        else if (drag == 3) { wide = was.Width - dx; Fit(); wide = Width; }
        int under = drag == 0 ? At(e.Location) : -1;
        if (under != over) { over = under; Invalidate(); }
        Cursor = under >= 0 ? Cursors.Hand : drag == 3 || (drag == 0 && Corner(e.Location)) ? Cursors.SizeNWSE : drag == 2 ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int pressed = drag; drag = 0;
        if (pressed >= 2) { Keep(); return; }
        int button = At(e.Location);
        var what = button == 0 ? Take : button == 1 ? Stop : button == 2 ? Dismiss : pressed == 1 && e.Y < ClientSize.Height - Foot ? Open : null;
        if (what != null) what();
    }

    protected override void OnMouseWheel(MouseEventArgs e) { wide = Width + Math.Sign(e.Delta) * Px(40); Fit(); wide = Width; Keep(); }
    protected override void OnMouseEnter(EventArgs e) { Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = -1; Invalidate(); }

    void Keep() { Extras.MiniPlace = wide + "," + right + "," + bottom; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int which, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4);   // rounded corners, on Windows 11
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); if (picture != null) picture.Dispose(); }
        base.Dispose(disposing);
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x8; return p; } }   // never takes focus, stays on top (TopMost would take it)
}
