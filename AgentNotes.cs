// Notes the agent keeps about programs, and reading Windows notifications.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

static class Notes
{
    const int Most = 4000;   // characters kept for one program; the oldest lines go first

    // "C:\...\Steam.exe", "Steam" and "https://store.steampowered.com/x" become "steam" and "store.steampowered.com".
    public static string Key(string app)
    {
        app = (app ?? "").Trim().Trim('"');
        var web = Regex.Match(app, @"^https?://(?:www\.)?([^/?#:]+)", RegexOptions.IgnoreCase);
        if (web.Success) app = web.Groups[1].Value;
        else
        {
            app = app.Substring(app.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            app = Regex.Replace(app, @"\.(exe|lnk)$", "", RegexOptions.IgnoreCase);
        }
        return Regex.Replace(app.ToLowerInvariant(), @"[^a-z0-9 ._-]", "").Trim(' ', '.');
    }

    public static string Read(string folder, string app)
    {
        var path = Path.Combine(folder, Key(app) + ".txt");
        return Key(app) != "" && File.Exists(path) ? File.ReadAllText(path) : "";
    }

    public static string Handle(string folder, string app, string add)
    {
        if (app.Trim() == "")
        {
            var names = new List<string>();
            if (Directory.Exists(folder)) foreach (var f in Directory.GetFiles(folder, "*.txt")) names.Add(Path.GetFileNameWithoutExtension(f));
            return names.Count == 0 ? "No notes yet." : "Notes exist for: " + string.Join(", ", names);
        }
        string key = Key(app);
        if (key == "") throw new ArgumentException("give the program's or site's name");
        if (add.Trim() == "") { var had = Read(folder, app); return had == "" ? "No notes on " + key + " yet." : had; }
        Directory.CreateDirectory(folder);
        var all = Read(folder, app) + "- " + Regex.Replace(add.Trim(), @"\s+", " ") + "\n";
        while (all.Length > Most && all.IndexOf('\n') < all.Length - 1) all = all.Substring(all.IndexOf('\n') + 1);
        if (all.Length > Most) all = all.Substring(all.Length - Most);
        File.WriteAllText(Path.Combine(folder, key + ".txt"), all);
        return "Noted for " + key + ".";
    }
}

// The notifications Windows has kept for this account, from its own database (winsqlite3 ships with Windows).
static class Notices
{
    [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);

    static byte[] Zero(string text) { return Encoding.UTF8.GetBytes(text + "\0"); }

    static string Column(IntPtr statement, int column)
    {
        var at = sqlite3_column_blob(statement, column);
        var bytes = new byte[sqlite3_column_bytes(statement, column)];
        if (at != IntPtr.Zero) Marshal.Copy(at, bytes, 0, bytes.Length);
        return Encoding.UTF8.GetString(bytes);
    }

    // The words of a notification, without its markup.
    public static string Words(string xml)
    {
        var parts = new List<string>();
        foreach (Match m in Regex.Matches(xml, @"<text[^>]*>(.*?)</text>", RegexOptions.Singleline))
        {
            var said = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (said != "") parts.Add(Regex.Replace(said, @"\s+", " "));
        }
        return string.Join(" | ", parts);
    }

    public static string Read(string find)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        if (!File.Exists(path)) return "Windows has kept no notifications for this account.";
        IntPtr db, statement;
        if (sqlite3_open_v2(Zero(path), out db, 1, IntPtr.Zero) != 0) { sqlite3_close(db); throw new Exception("Windows would not open its notification list"); }
        var said = new StringBuilder();
        try
        {
            var sql = "select h.PrimaryId, n.Payload, n.ArrivalTime from Notification n join NotificationHandler h on n.HandlerId = h.RecordId where n.Type = 'toast' order by n.ArrivalTime desc limit 100";
            if (sqlite3_prepare_v2(db, Zero(sql), -1, out statement, IntPtr.Zero) != 0) throw new Exception("this version of Windows keeps notifications in a way Box does not know");
            int shown = 0;
            while (shown < 20 && sqlite3_step(statement) == 100)
            {
                var words = Words(Column(statement, 1));
                var line = DateTime.FromFileTime(sqlite3_column_int64(statement, 2)).ToString("d MMM HH:mm") + "  " + Column(statement, 0).Split('!')[0] + ": " + words;
                if (words == "" || (find != "" && line.IndexOf(find, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                said.Append(line.Length > 400 ? line.Substring(0, 400) + "..." : line).Append('\n'); shown++;
            }
            sqlite3_finalize(statement);
        }
        finally { sqlite3_close(db); }
        return said.Length == 0 ? "No matching notifications." : said.ToString();
    }
}
