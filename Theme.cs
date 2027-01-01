// Box's looks. The windows are written in the Midnight colours; Paint swaps in the chosen theme.
// "sunflower" and "sunflower-ink" are based on the sunflower-riso-green theme, including its flower;
// "tartan" is based on tartan-knight-mono, including its tartan wallpaper and knight;
// "grove" is based on amber-dither-grove, including its dithered tree and monitor.
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Media = System.Windows.Media;

class Theme
{
    public string Id, Name, Back, Fore, Bar, Card, Line, Dim, Hover, Font;
    public int Radius;
    public string Header;   // the picture behind the header: null, "sunflower" or "knight"

    const string Sans = "Segoe UI Variable Text, Segoe UI", Mono = "IBM Plex Mono, Cascadia Mono, Consolas";

    public static readonly Theme[] All =
    {
        new Theme { Id = "midnight", Name = "Midnight", Back = "#0B0E18", Fore = "#EEF1FA", Bar = "#11162A", Card = "#1E253C", Line = "#323C5E",
            Dim = "#98A3C3", Hover = "#1E253C", Font = Sans, Radius = 8, Header = "moon" },
        new Theme { Id = "sunflower", Name = "Sunflower", Back = "#446A59", Fore = "#ECE5D2", Bar = "#1D1D1B", Card = "#050A08", Line = "#111111",
            Dim = "#D3DACB", Hover = "#29382F", Font = Mono, Header = "sunflower" },
        new Theme { Id = "sunflower-ink", Name = "Sunflower Ink", Back = "#1D1D1B", Fore = "#ECE5D2", Bar = "#111613", Card = "#446958", Line = "#446958",
            Dim = "#A9BBA9", Hover = "#29382F", Font = Mono, Header = "sunflower" },
        new Theme { Id = "tartan", Name = "Tartan Knight", Back = "#F3F2F0", Fore = "#1C1C1C", Bar = "#DAD9D8", Card = "#ADACAB", Line = "#111111",
            Dim = "#3A4F47", Hover = "#DAD9D8", Font = Mono, Header = "knight" },
        new Theme { Id = "grove", Name = "Amber Grove", Back = "#180A00", Fore = "#FFC21A", Bar = "#231003", Card = "#3D2208", Line = "#A8621A",
            Dim = "#E08E1F", Hover = "#3D2208", Font = Mono, Header = "grove" },
    };

    public static Theme Now
    {
        get { string id = Extras.ThemeId; foreach (var t in All) if (t.Id == id) return t; return All[0]; }
    }

    public static string Paint(string xaml)
    {
        var t = Now;
        xaml = Regex.Replace(xaml, "#(000000|FFFFFF|0C0C0C|262626|333333|9A9A9A)(?![0-9A-Fa-f])", delegate(Match m)
        {
            switch (m.Groups[1].Value)
            {
                case "000000": return t.Back;
                case "FFFFFF": return t.Fore;
                case "0C0C0C": return t.Bar;
                case "262626": return t.Card;
                case "333333": return t.Line;
                default: return t.Dim;
            }
        });
        return xaml.Replace(Sans, t.Font).Replace("CornerRadius='8'", "CornerRadius='" + t.Radius + "'")
            .Replace("CornerRadius='12'", "CornerRadius='" + t.Radius * 3 / 2 + "'");
    }

    public static Media.Brush Brush(string colour) { return new Media.SolidColorBrush((Media.Color)Media.ColorConverter.ConvertFromString(colour)); }
    public static System.Drawing.Color Gdi(string colour) { return System.Drawing.ColorTranslator.FromHtml(colour); }

    // Pale backgrounds need darker warning colours.
    public bool Light { get { return Gdi(Back).GetBrightness() > 0.6f; } }

    // The tartan wallpaper, one 200x200 tile: "t" lines fill it, "h" lines repeat the weave in thin stripes on top.
    public static Media.Brush Tartan()
    {
        var tile = new Media.DrawingGroup(); var weave = new Media.DrawingGroup();
        var stripes = new Media.GeometryGroup();
        for (int y = 0; y < 200; y += 5) stripes.Children.Add(new Media.RectangleGeometry(new System.Windows.Rect(0, y + 2.5, 200, 2.5)));
        weave.ClipGeometry = stripes;
        foreach (var part in Lines("tartan.txt"))
            if (part[0] != "k") (part[0] == "t" ? tile : weave).Children.Add(new Media.GeometryDrawing(Brush(part[1]), null, Media.Geometry.Parse(part[2])));
        tile.Children.Add(weave);
        tile.ClipGeometry = new Media.RectangleGeometry(new System.Windows.Rect(0, 0, 200, 200));
        var brush = new Media.DrawingBrush(tile) { TileMode = Media.TileMode.Tile, Stretch = Media.Stretch.Fill,
            ViewportUnits = Media.BrushMappingMode.Absolute, Viewport = new System.Windows.Rect(0, 0, 100, 100) };
        brush.Freeze();
        return brush;
    }

    // The knight: one-pixel-high runs in three greys on a 330x518 sheet, the "k" lines.
    public static Media.ImageSource Knight()
    {
        var drawing = new Media.DrawingGroup();
        drawing.Children.Add(new Media.GeometryDrawing(Media.Brushes.Transparent, null, new Media.RectangleGeometry(new System.Windows.Rect(0, 0, 330, 518))));
        foreach (var part in Lines("tartan.txt"))
            if (part[0] == "k")
            {
                // Darker than the original greys, so he stands out from the tartan at this small size.
                var grey = part[1] == "#adacab" ? "#6F6E6C" : part[1] == "#dad9d8" ? "#BDBCBA" : part[1];
                drawing.Children.Add(new Media.GeometryDrawing(null, new Media.Pen(Brush(grey), 1), Media.Geometry.Parse(part[2])));
            }
        var image = new Media.DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    // The grove: one line of one-pixel-high amber runs on an 800x450 sheet.
    public static Media.ImageSource Grove()
    {
        var drawing = new Media.DrawingGroup();
        drawing.Children.Add(new Media.GeometryDrawing(Media.Brushes.Transparent, null, new Media.RectangleGeometry(new System.Windows.Rect(0, 0, 800, 450))));
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("grove.txt")))
            drawing.Children.Add(new Media.GeometryDrawing(null, new Media.Pen(Brush("#FF9B10"), 1.02), Media.Geometry.Parse(reader.ReadLine())));
        drawing.Transform = new Media.TranslateTransform(0, 0.5);
        var image = new Media.DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    // Midnight's sky on a 330x300 sheet: a crescent moon with a soft glow, and a few stars.
    public static Media.ImageSource Night()
    {
        var sky = new Media.DrawingGroup();
        Action<Media.Brush, Media.Geometry> draw = delegate(Media.Brush fill, Media.Geometry shape) { sky.Children.Add(new Media.GeometryDrawing(fill, null, shape)); };
        Func<double, double, double, Media.Geometry> circle = delegate(double x, double y, double r) { return new Media.EllipseGeometry(new System.Windows.Point(x, y), r, r); };
        draw(Media.Brushes.Transparent, new Media.RectangleGeometry(new System.Windows.Rect(0, 0, 330, 300)));
        var glow = new Media.RadialGradientBrush(Media.Color.FromArgb(0x55, 0x8F, 0xA6, 0xFF), Media.Color.FromArgb(0, 0x8F, 0xA6, 0xFF));
        draw(glow, circle(226, 52, 74));
        draw(Brush("#E4E9FF"), Media.Geometry.Combine(circle(226, 52, 30), circle(241, 42, 27), Media.GeometryCombineMode.Exclude, null));
        int[,] stars = { { 112, 34, 4 }, { 288, 28, 4 }, { 166, 76, 3 }, { 298, 62, 5 }, { 76, 62, 2 }, { 262, 60, 2 }, { 188, 22, 2 } };
        for (int i = 0; i < stars.GetLength(0); i++)
        {
            double x = stars[i, 0], y = stars[i, 1], r = stars[i, 2];
            var star = new Media.StreamGeometry();
            using (var pen = star.Open())
            {
                pen.BeginFigure(new System.Windows.Point(x, y - r * 1.6), true, true);
                foreach (var tip in new[] { new System.Windows.Point(x + r * 1.6, y), new System.Windows.Point(x, y + r * 1.6), new System.Windows.Point(x - r * 1.6, y), new System.Windows.Point(x, y - r * 1.6) })
                    pen.QuadraticBezierTo(new System.Windows.Point(x, y), tip, true, false);
            }
            draw(Brush(r > 3 ? "#C9D2FF" : "#7F8CB8"), star);
        }
        var image = new Media.DrawingImage(sky);
        image.Freeze();
        return image;
    }

    static System.Collections.Generic.IEnumerable<string[]> Lines(string resource)
    {
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)))
        {
            string line;
            while ((line = reader.ReadLine()) != null) yield return line.Split(new[] { ' ' }, 3);
        }
    }

    // The theme's sunflower: three-ink paths on a 2000x1125 sheet, one "ink path" per line.
    public static Media.ImageSource Art()
    {
        var drawing = new Media.DrawingGroup();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("sunflower.txt")))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var ink = Brush(line[0] == 'c' ? "#ECE5D2" : line[0] == 'k' ? "#1B1B1B" : "#446958");
                drawing.Children.Add(new Media.GeometryDrawing(ink, null, Media.Geometry.Parse("F1 " + line.Substring(2))));
            }
        }
        var image = new Media.DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
