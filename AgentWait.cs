// Waiting for things that only show as pixels: words in a game, a colour, a moving progress bar.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    static Color Pixel(System.Drawing.Point at)
    {
        using (var one = new Bitmap(1, 1))
        {
            using (var g = Graphics.FromImage(one)) g.CopyFromScreen(at, System.Drawing.Point.Empty, new Size(1, 1));
            return one.GetPixel(0, 0);
        }
    }

    // Close enough: video and smooth edges are never exactly the colour asked for.
    public static bool Near(Color a, Color b) { return Math.Abs(a.R - b.R) <= 32 && Math.Abs(a.G - b.G) <= 32 && Math.Abs(a.B - b.B) <= 32; }

    public static void WaitForPicture(Message m, double scale, int seconds)
    {
        bool gone = Agent.Text(m, "gone") == "True", changed = Agent.Text(m, "changed") == "True";
        string color = Agent.Text(m, "color"), words = Agent.Text(m, "seen");
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var part = screen;
        if (Agent.Text(m, "window") != "") part = Rectangle.Intersect(screen, Seen(Target(Agent.Text(m, "window"))));
        else if (Agent.Text(m, "width") != "")
            part = Rectangle.Intersect(screen, new Rectangle((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale),
                (int)(Agent.Number(m, "width") / scale), (int)(Agent.Number(m, "height") / scale)));
        if (part.Width < 1 || part.Height < 1) throw new ArgumentException("that part of the screen is empty");
        var wanted = Color.Empty; var at = System.Drawing.Point.Empty; Bitmap before = null;
        if (color != "")
        {
            wanted = ColorTranslator.FromHtml(color.StartsWith("#") ? color : "#" + color);
            at = new System.Drawing.Point((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale));
        }
        if (changed) before = Grab(part);
        var until = DateTime.Now.AddSeconds(seconds);
        try
        {
            do
            {
                if (changed)
                {
                    using (var now = Grab(part)) if (!Difference(before, now).IsEmpty) return;
                }
                else if ((color != "" ? Near(Pixel(at), wanted) : Spots(OnScreen(part), words).Count > 0) != gone) return;
                Thread.Sleep(changed || color != "" ? 100 : 400);
            }
            while (DateTime.Now < until);
        }
        finally { if (before != null) before.Dispose(); }
        throw new Exception("it did not happen within " + seconds + " seconds");
    }

    static Bitmap Grab(Rectangle part)
    {
        var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(part.Location, System.Drawing.Point.Empty, part.Size);
        return picture;
    }
}
