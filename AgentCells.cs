// Reading small fixed places, such as the squares of a card or a row of counters, where ordinary text reading fails:
// each is cut out and set out as black text on white, or, for a font taught to Box, matched by the shape of each
// character, which is quicker and reads tilted and outlined digits that text recognition misses.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Text;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    const int MostCells = 250;

    // One cell as black ink on white. Light lettering on a dark or strong colour is turned the right way round.
    static bool[,] CellInk(Bitmap cell)
    {
        var ink = new bool[cell.Width, cell.Height];
        int dark = 0;
        for (int y = 0; y < cell.Height; y++) for (int x = 0; x < cell.Width; x++) if (cell.GetPixel(x, y).G < 150) { ink[x, y] = true; dark++; }
        if (dark > cell.Width * cell.Height / 2)
        {
            // mostly dark: the lettering is whatever stands out from that, darker (a marked square) or lighter
            var greens = new List<int>();
            for (int y = 0; y < cell.Height; y++) for (int x = 0; x < cell.Width; x++) greens.Add(cell.GetPixel(x, y).G);
            greens.Sort();
            int back = greens[greens.Count / 2], darker = greens.Count(g => g * 2 < back);
            for (int y = 0; y < cell.Height; y++) for (int x = 0; x < cell.Width; x++) { int g = cell.GetPixel(x, y).G; ink[x, y] = darker * 12 > greens.Count ? g * 2 < back : g > back + 90; }
        }
        return ink;
    }

    // The shapes in a cell, left to right, each as a 12 by 18 grid and its proportions.
    public static List<float[]> Glyphs(bool[,] ink)
    {
        int w = ink.GetLength(0), h = ink.GetLength(1);
        var seen = new bool[w, h];
        var found = new List<Tuple<int, float[]>>();
        var tall = new List<int>();
        for (int sx = 0; sx < w; sx++) for (int sy = 0; sy < h; sy++)
        {
            if (!ink[sx, sy] || seen[sx, sy]) continue;
            var px = new List<System.Drawing.Point>(); var todo = new Stack<System.Drawing.Point>(); todo.Push(new System.Drawing.Point(sx, sy)); seen[sx, sy] = true;
            bool edge = false;
            while (todo.Count > 0)
            {
                var p = todo.Pop(); px.Add(p); if (p.X == 0 || p.X == w - 1) edge = true;
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                {
                    int x = p.X + dx, y = p.Y + dy;
                    if (x >= 0 && y >= 0 && x < w && y < h && ink[x, y] && !seen[x, y]) { seen[x, y] = true; todo.Push(new System.Drawing.Point(x, y)); }
                }
            }
            int x0 = px.Min(p => p.X), x1 = px.Max(p => p.X), y0 = px.Min(p => p.Y), y1 = px.Max(p => p.Y), gh = y1 - y0 + 1, gw = x1 - x0 + 1;
            if (edge || gh < h * 0.25) continue;   // rings, borders and specks
            int parts = gw > gh * 1.0 ? 2 : 1;   // two characters touching
            for (int k = 0; k < parts; k++)
            {
                int a0 = x0 + gw * k / parts, a1 = x0 + gw * (k + 1) / parts;
                var cell = new float[217];
                for (int j = 0; j < 18; j++) for (int i = 0; i < 12; i++)
                {
                    int on = 0;
                    for (int u = 0; u < 3; u++) for (int v = 0; v < 3; v++)
                        if (ink[Math.Min((int)(a0 + (i + (u + .5) / 3) * (a1 - a0) / 12.0), w - 1), Math.Min((int)(y0 + (j + (v + .5) / 3) * gh / 18.0), h - 1)]) on++;
                    cell[j * 12 + i] = on / 9f;
                }
                cell[216] = (a1 - a0) / (float)gh;
                found.Add(Tuple.Create(a0, cell)); tall.Add(gh);
            }
        }
        // a small letter beside a large number is not part of it
        int most = tall.Count == 0 ? 0 : tall.Max();
        return found.Where((f, i) => tall[i] * 10 >= most * 7).OrderBy(f => f.Item1).Select(f => f.Item2).ToList();
    }

    public static string Shape(float[] g) { return string.Join(",", g.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))); }

    // What the shapes spell, going by samples "character grid"; empty when any of them is like none.
    public static string Spell(List<float[]> glyphs, List<Tuple<char, float[]>> samples)
    {
        var said = new StringBuilder();
        foreach (var g in glyphs)
        {
            char best = ' '; float near = 0.13f;
            foreach (var s in samples)
            {
                float d = 0; for (int i = 0; i < 216; i++) d += Math.Abs(g[i] - s.Item2[i]);
                d = d / 216 + Math.Abs(g[216] - s.Item2[216]) * 0.25f;
                if (d < near) { near = d; best = s.Item1; }
            }
            if (best == ' ') return "";
            said.Append(best);
        }
        return said.ToString();
    }

    // Each cell set out on a white sheet behind a word, several ways, and the most common reading of each taken.
    static string[] Recognised(List<bool[,]> cells)
    {
        var votes = cells.Select(c => new Dictionary<string, int>()).ToArray();
        foreach (var way in new[] { new[] { 64, 44, 30 }, new[] { 84, 44, 30 }, new[] { 64, 26, 24 } })
        {
            int high = way[0], gap = way[1], across = 5, rows = (cells.Count + across - 1) / across;
            var widths = cells.Select(c => high * c.GetLength(0) / c.GetLength(1)).ToArray();
            int wide = widths.Max() + gap;
            using (var sheet = new Bitmap(110 + across * wide, rows * (high + 24)))
            {
                using (var g = Graphics.FromImage(sheet))
                {
                    g.Clear(Color.White); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    for (int i = 0; i < cells.Count; i++)
                        using (var piece = new Bitmap(cells[i].GetLength(0), cells[i].GetLength(1)))
                        {
                            for (int y = 0; y < piece.Height; y++) for (int x = 0; x < piece.Width; x++) piece.SetPixel(x, y, cells[i][x, y] ? Color.Black : Color.White);
                            g.DrawImage(piece, 110 + i % across * wide, i / across * (high + 24), widths[i], high);
                        }
                    using (var font = new Font("Segoe UI", way[2], GraphicsUnit.Pixel))
                        for (int r = 0; r < rows; r++) g.DrawString("Row", font, Brushes.Black, 10, r * (high + 24) + high / 5);
                }
                var read = new Dictionary<int, SortedList<double, string>>();
                foreach (var line in Lines(sheet)) foreach (var word in line.Parts)
                {
                    if (word.Box.X < 104) continue;
                    int row = (int)((word.Box.Y + word.Box.Height / 2.0) / (high + 24)), column = (int)((word.Box.X + word.Box.Width / 2.0 - 110 + gap / 2.0) / wide), at = row * across + column;
                    if (column < 0 || column >= across || at >= cells.Count) continue;
                    SortedList<double, string> parts; if (!read.TryGetValue(at, out parts)) read[at] = parts = new SortedList<double, string>();
                    parts[word.Box.X] = word.Text;
                }
                foreach (var one in read)
                {
                    var text = string.Join("", one.Value.Values);
                    // in something that is mostly digits, the letters that look like digits are digits
                    if (text.Any(char.IsDigit)) text = text.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('S', '5');
                    int had; votes[one.Key].TryGetValue(text, out had); votes[one.Key][text] = had + 10 + text.Length;
                }
            }
        }
        return votes.Select(v => v.Count == 0 ? "" : v.OrderByDescending(p => p.Value).First().Key).ToArray();
    }

    // Which of several sets of spots are all one colour: a finished line on a card, a row of lights.
    public static Message Filled(Message m, double scale)
    {
        var groups = m.ContainsKey("groups") ? m["groups"] as IList : null;
        if (groups == null || groups.Count == 0 || groups.Count > 200) throw new ArgumentException("filled needs color and groups: lists of [x,y] spots");
        var wanted = ColorTranslator.FromHtml(Agent.Text(m, "color"));
        int off = Agent.Text(m, "tolerance") == "" ? 40 : Agent.Number(m, "tolerance");
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var full = new List<int>();
        using (var picture = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb))
        {
            using (Pointer.Aside()) using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
            for (int i = 0; i < groups.Count; i++)
            {
                var spots = groups[i] as IList;
                if (spots == null || spots.Count == 0) continue;
                bool all = true;
                foreach (object one in spots)
                {
                    var p = one as IList;
                    int x = (int)Math.Round(Convert.ToDouble(p[0]) / scale), y = (int)Math.Round(Convert.ToDouble(p[1]) / scale);
                    if (!screen.Contains(x, y)) { all = false; break; }
                    var c = picture.GetPixel(x, y);
                    if (Math.Abs(c.R - wanted.R) > off || Math.Abs(c.G - wanted.G) > off || Math.Abs(c.B - wanted.B) > off) { all = false; break; }
                }
                if (all) full.Add(i);
            }
        }
        return new Message { { "ok", true }, { "count", full.Count }, { "text", full.Count == 0 ? "None are filled." : "filled: " + string.Join(", ", full) } };
    }

    // read_picture with cells: [[x,y,width,height],...] in screenshot pixels. One line "text @ x,y" for each that reads.
    // With glyphs: true, the shapes of each instead, for teaching a font.
    public static Message ReadCells(Message m, double scale)
    {
        var listed = m["cells"] as IList;
        if (listed == null || listed.Count == 0 || listed.Count > MostCells) throw new ArgumentException("cells must be 1 to " + MostCells + " of [x,y,width,height]");
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var places = new List<Rectangle>();
        foreach (object one in listed)
        {
            var r = one as IList;
            if (r == null || r.Count != 4) throw new ArgumentException("each cell is [x,y,width,height]");
            var at = Rectangle.Intersect(screen, new Rectangle((int)Math.Round(Convert.ToDouble(r[0]) / scale), (int)Math.Round(Convert.ToDouble(r[1]) / scale),
                (int)Math.Round(Convert.ToDouble(r[2]) / scale), (int)Math.Round(Convert.ToDouble(r[3]) / scale)));
            if (at.Width < 6 || at.Height < 6) throw new ArgumentException("a cell is outside the screen or too small");
            places.Add(at);
        }
        var cells = new List<bool[,]>();
        var around = places.Aggregate(Rectangle.Union);
        using (var picture = new Bitmap(around.Width, around.Height, PixelFormat.Format32bppArgb))
        {
            using (Pointer.Aside()) using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(around.Location, System.Drawing.Point.Empty, around.Size);
            foreach (var p in places)
                using (var cut = picture.Clone(new Rectangle(p.X - around.X, p.Y - around.Y, p.Width, p.Height), PixelFormat.Format32bppArgb))
                    cells.Add(CellInk(cut));
        }
        var said = new StringBuilder();
        if (Agent.Text(m, "glyphs") == "True")
        {
            for (int i = 0; i < cells.Count; i++) said.Append(i).Append(':').Append(string.Join(";", Glyphs(cells[i]).Select(Shape))).Append('\n');
            return new Message { { "ok", true }, { "text", said.ToString() } };
        }
        string[] texts;
        if (Agent.Text(m, "samples") != "")
        {
            var samples = Agent.Text(m, "samples").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(l => l.Length > 2)
                .Select(l => Tuple.Create(l[0], l.Substring(2).Trim().Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray())).ToList();
            texts = cells.Select(c => Spell(Glyphs(c), samples)).ToArray();
        }
        else texts = Recognised(cells);
        for (int i = 0; i < texts.Length; i++)
            if (texts[i] != "") said.Append(texts[i]).Append(" @ ").Append((int)((places[i].X + places[i].Width / 2) * scale)).Append(',').Append((int)((places[i].Y + places[i].Height / 2) * scale)).Append('\n');
        return new Message { { "ok", true }, { "text", said.Length == 0 ? "No text found." : "text @ centre (click with x and y)\n" + said } };
    }
}
