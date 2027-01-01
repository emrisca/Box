// Box's looks. The windows are written in placeholder black-and-white; Paint swaps in the chosen theme.
// "default" is based on vscode-ubuntu-soft-dark.
// "sunflower" and "sunflower-ink" are based on the sunflower-riso-green theme, including its flower;
// "tartan" is based on tartan-knight-mono, including its tartan wallpaper and knight;
// "grove" is based on amber-dither-grove, including its dithered tree and monitor;
// "eyes" is based on blacked-out-eyes (Eyes.cs).
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Media = System.Windows.Media;

class Theme
{
    public string Id, Name, Back, Fore, Bar, Card, Line, Dim, Hover, Font;
    public int Radius;
    string accent, onAccent;   // the main button, selected tab and lit dots; plain themes use their text colours
    public string Accent { get { return accent ?? Fore; } set { accent = value; } }
    public string OnAccent { get { return onAccent ?? Back; } set { onAccent = value; } }
    public string Header;   // the picture behind the header: null, "sunflower" or "knight"

    const string Sans = "Segoe UI Variable Text, Segoe UI", Mono = "IBM Plex Mono, Cascadia Mono, Consolas";

    public static readonly Theme[] All =
    {
        new Theme { Id = "default", Name = "Default", Back = "#222222", Fore = "#EEFFFF", Bar = "#1E1C19", Card = "#36322D", Line = "#474440",
            Dim = "#A9A49C", Hover = "#2E2A25", Accent = "#EE8241", OnAccent = "#1E1C19", Font = Sans, Radius = 4 },
        new Theme { Id = "sunflower", Name = "Sunflower", Back = "#446A59", Fore = "#ECE5D2", Bar = "#1D1D1B", Card = "#050A08", Line = "#111111",
            Dim = "#D3DACB", Hover = "#29382F", Font = Mono, Header = "sunflower" },
        new Theme { Id = "sunflower-ink", Name = "Sunflower Ink", Back = "#1D1D1B", Fore = "#ECE5D2", Bar = "#111613", Card = "#446958", Line = "#446958",
            Dim = "#A9BBA9", Hover = "#29382F", Font = Mono, Header = "sunflower" },
        new Theme { Id = "tartan", Name = "Tartan Knight", Back = "#F3F2F0", Fore = "#1C1C1C", Bar = "#DAD9D8", Card = "#ADACAB", Line = "#111111",
            Dim = "#3A4F47", Hover = "#DAD9D8", Font = Mono, Header = "knight" },
        new Theme { Id = "grove", Name = "Amber Grove", Back = "#180A00", Fore = "#FFC21A", Bar = "#231003", Card = "#3D2208", Line = "#A8621A",
            Dim = "#E08E1F", Hover = "#3D2208", Font = Mono, Header = "grove" },
        new Theme { Id = "eyes", Name = "Blacked Out", Back = "#010204", Fore = "#F2F2F2", Bar = "#0D0E10", Card = "#2B2B2B", Line = "#4A4A4A",
            Dim = "#9E9E9E", Hover = "#1C1C1C", Font = Mono, Header = "eyes" },
    };

    public static Theme Now
    {
        get { string id = Extras.ThemeId; foreach (var t in All) if (t.Id == id) return t; return All[0]; }
    }

    public static string Paint(string xaml)
    {
        var t = Now;
        // The main button of a window is written as white with black text.
        xaml = xaml.Replace("Background='#FFFFFF' Foreground='#000000' BorderBrush='#FFFFFF'",
            "Background='" + t.Accent + "' Foreground='" + t.OnAccent + "' BorderBrush='" + t.Accent + "'");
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
