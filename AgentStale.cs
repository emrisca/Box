// A click by position is only as good as the look it came from. The helper remembers which window was where when
// it last answered the agent, and refuses the click if something else is now under that spot.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    static List<KeyValuePair<IntPtr, Rectangle>> seenWindows;
    static Size seenSize;

    static List<KeyValuePair<IntPtr, Rectangle>> Layout()
    {
        var all = new List<KeyValuePair<IntPtr, Rectangle>>();
        foreach (var w in Windows()) if (Real(w) && !IsIconic(w)) all.Add(new KeyValuePair<IntPtr, Rectangle>(w, Seen(w)));   // top first
        return all;
    }

    static Bitmap seenPicture;   // what the agent was shown, until it acts again

    // showed: the agent was given a picture or the words of the screen. acted: something has changed since then.
    public static void Remember(bool showed, bool acted)
    {
        seenWindows = Layout(); seenSize = Agent.Desktop_().Size;
        if (!showed && !acted) return;
        if (seenPicture != null) { seenPicture.Dispose(); seenPicture = null; }
        if (showed && !acted) seenPicture = Grab(new Rectangle(System.Drawing.Point.Empty, seenSize));
    }

    // The part of two pictures that differs, from 0 to 1.
    public static double Differing(Bitmap a, Bitmap b)
    {
        int changed = 0, all = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2, all++)
            {
                Color one = a.GetPixel(x, y), two = b.GetPixel(x, y);
                if (Math.Abs(one.R - two.R) > 24 || Math.Abs(one.G - two.G) > 24 || Math.Abs(one.B - two.B) > 24) changed++;
            }
        return all == 0 ? 0 : (double)changed / all;
    }

    // Content can change inside a window that has not moved: a list reorders, a page finishes loading.
    static void SameThere(System.Drawing.Point at)
    {
        if (seenPicture == null) return;
        var spot = Rectangle.Intersect(new Rectangle(at.X - 24, at.Y - 24, 48, 48), new Rectangle(System.Drawing.Point.Empty, seenSize));
        if (spot.Width < 8 || spot.Height < 8) return;
        using (var then = seenPicture.Clone(spot, PixelFormat.Format32bppArgb))
        using (var now = Grab(spot))
        {
            if (Differing(then, now) < 0.3) return;
            System.Threading.Thread.Sleep(150);
            // still moving (a video, a game): the agent cannot have expected it to hold still
            using (var later = Grab(spot)) if (Differing(now, later) > 0.05) return;
        }
        throw new Exception("what is at that spot has changed since you last looked, so nothing was clicked; look again");
    }

    public static void MustBeAsSeen(System.Drawing.Point at, bool content)
    {
        if (seenWindows == null) return;
        if (seenSize != Agent.Desktop_().Size) throw new Exception("the Box desktop changed size since you last looked, so nothing was clicked; look again");
        var now = Layout();
        var was = seenWindows.Find(w => w.Value.Contains(at));
        var nowAt = now.Find(w => w.Value.Contains(at));
        if (was.Key == nowAt.Key && Math.Abs(was.Value.X - nowAt.Value.X) < 8 && Math.Abs(was.Value.Y - nowAt.Value.Y) < 8
            && Math.Abs(was.Value.Width - nowAt.Value.Width) < 8 && Math.Abs(was.Value.Height - nowAt.Value.Height) < 8) { if (content) SameThere(at); return; }
        string what = nowAt.Key == IntPtr.Zero ? "that spot is now empty desktop" : was.Key == nowAt.Key ? "\"" + Title(nowAt.Key) + "\" moved or changed size" : "\"" + Title(nowAt.Key) + "\" is now at that spot";
        throw new Exception(what + " since you last looked, so nothing was clicked; look again");
    }
}
