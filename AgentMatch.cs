// Finding a small picture on the screen, for icons, cards and game pieces that are not words. Compared in grey,
// first shrunk to find likely places and then at full size there, which keeps it quick.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    class Grey
    {
        public int W, H; public byte[] P;

        public static Grey Of(Bitmap picture)
        {
            var g = new Grey { W = picture.Width, H = picture.Height, P = new byte[picture.Width * picture.Height] };
            var data = picture.LockBits(new Rectangle(0, 0, g.W, g.H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var line = new byte[g.W * 4];
            for (int y = 0; y < g.H; y++)
            {
                Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), line, 0, line.Length);
                for (int x = 0; x < g.W; x++) g.P[y * g.W + x] = (byte)((line[x * 4 + 2] * 299 + line[x * 4 + 1] * 587 + line[x * 4] * 114) / 1000);
            }
            picture.UnlockBits(data);
            return g;
        }

        public Grey Shrink(int by)
        {
            if (by <= 1) return this;
            var g = new Grey { W = W / by, H = H / by }; g.P = new byte[g.W * g.H];
            for (int y = 0; y < g.H; y++)
                for (int x = 0; x < g.W; x++)
                {
                    int sum = 0;
                    for (int j = 0; j < by; j++) for (int i = 0; i < by; i++) sum += P[(y * by + j) * W + x * by + i];
                    g.P[y * g.W + x] = (byte)(sum / (by * by));
                }
            return g;
        }

        // The average difference per pixel with part placed at x, y, giving up once it is sure to exceed most.
        public int Off(Grey part, int x, int y, int most)
        {
            long limit = (long)most * part.W * part.H, sum = 0;
            for (int j = 0; j < part.H; j++)
            {
                int a = (y + j) * W + x, b = j * part.W;
                for (int i = 0; i < part.W; i++) sum += Math.Abs(P[a + i] - part.P[b + i]);
                if (sum > limit) return most + 1;
            }
            return (int)(sum / (part.W * part.H));
        }
    }

    const int Alike = 14;   // grey levels of average difference still counted as the same picture

    // Where part appears in whole: each place once, best first.
    public static List<Rectangle> Match(Bitmap whole, Bitmap part)
    {
        var found = new List<Rectangle>();
        if (part.Width > whole.Width || part.Height > whole.Height) return found;
        Grey big = Grey.Of(whole), small = Grey.Of(part);
        int least = Math.Min(small.W, small.H), by = least >= 32 ? 4 : least >= 16 ? 2 : 1;
        Grey coarseBig = big.Shrink(by), coarseSmall = small.Shrink(by);
        var likely = new List<int[]>();
        // shrinking moves edges by part of a pixel, so the first pass is more forgiving
        int loose = by == 1 ? Alike : Alike * 2 + 6;
        for (int y = 0; y + coarseSmall.H <= coarseBig.H; y++)
            for (int x = 0; x + coarseSmall.W <= coarseBig.W; x++)
            {
                int off = coarseBig.Off(coarseSmall, x, y, loose);
                if (off <= loose) likely.Add(new[] { off, x * by, y * by });
            }
        var exact = new List<int[]>();
        foreach (var place in likely.OrderBy(l => l[0]).Take(600))
        {
            int best = Alike + 1, bx = 0, byy = 0;
            for (int y = Math.Max(0, place[2] - by); y <= Math.Min(big.H - small.H, place[2] + by); y++)
                for (int x = Math.Max(0, place[1] - by); x <= Math.Min(big.W - small.W, place[1] + by); x++)
                {
                    int off = big.Off(small, x, y, Math.Min(best, Alike));
                    if (off < best) { best = off; bx = x; byy = y; }
                }
            if (best <= Alike) exact.Add(new[] { best, bx, byy });
        }
        foreach (var place in exact.OrderBy(e => e[0]))
        {
            var r = new Rectangle(place[1], place[2], small.W, small.H);
            if (!found.Exists(had => Math.Abs(had.X - r.X) < small.W / 2 + 1 && Math.Abs(had.Y - r.Y) < small.H / 2 + 1)) found.Add(r);
            if (found.Count >= 40) break;
        }
        return found;
    }

    static Bitmap FromPng(string base64)
    {
        using (var memory = new MemoryStream(Convert.FromBase64String(base64)))
        using (var loaded = new Bitmap(memory)) return loaded.Clone(new Rectangle(0, 0, loaded.Width, loaded.Height), PixelFormat.Format32bppArgb);
    }

    // The part of the screen a request is about: a window, x,y,width,height in screenshot pixels, or all of it.
    static Rectangle Area(Message m, double scale)
    {
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var part = screen;
        if (Agent.Text(m, "window") != "") part = Rectangle.Intersect(screen, Seen(Target(Agent.Text(m, "window"))));
        else if (Agent.Text(m, "width") != "")
            part = Rectangle.Intersect(screen, new Rectangle((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale),
                (int)(Agent.Number(m, "width") / scale), (int)(Agent.Number(m, "height") / scale)));
        if (part.Width < 1 || part.Height < 1) throw new ArgumentException("that part of the screen is empty");
        return part;
    }

    // A piece of the screen at its real size, to look for later.
    public static Message Crop(Message m, double scale)
    {
        var part = Area(m, scale);
        if (Agent.Text(m, "width") == "" || part.Width < 8 || part.Height < 8 || part.Width * part.Height > 250000) throw new ArgumentException("give x, y, width and height of a small piece of the screen, 8 pixels or more each way");
        using (var picture = Grab(part))
        {
            var grey = Grey.Of(picture);
            if (grey.P.Max() - grey.P.Min() < 24) throw new ArgumentException("that piece is a plain colour, which would match almost anywhere; take in an edge or a shape");
            var png = new MemoryStream();
            picture.Save(png, ImageFormat.Png);
            return new Message { { "ok", true }, { "crop", Convert.ToBase64String(png.ToArray()) } };
        }
    }

    public static Message FindPictures(Message m, double scale)
    {
        var part = Area(m, scale);
        var said = new StringBuilder();
        var spots = new List<Tuple<string, int, int>>();
        object given;
        var list = m.TryGetValue("pictures", out given) ? given as System.Collections.IEnumerable : null;
        if (list == null) throw new ArgumentException("give pictures");
        using (var screen = Grab(part))
            foreach (Message wanted in list)
                using (var picture = FromPng(Agent.Text(wanted, "png")))
                    foreach (var r in Match(screen, picture))
                        spots.Add(Tuple.Create(Agent.Text(wanted, "name"), (int)((part.X + r.X + r.Width / 2) * scale), (int)((part.Y + r.Y + r.Height / 2) * scale)));
        // top to bottom, then left to right, as cards and lists are read
        foreach (var s in spots.OrderBy(s => s.Item3 / 20).ThenBy(s => s.Item2)) said.Append(s.Item1).Append(" @ ").Append(s.Item2).Append(',').Append(s.Item3).Append('\n');
        return new Message { { "ok", true }, { "count", spots.Count }, { "text", spots.Count == 0 ? "None of those pictures are on screen." : said.ToString() } };
    }
}
