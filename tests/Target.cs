// A window with awkward things in it, for testing agent mode. Every change is written to target.state
// next to the program, so a test can check what really happened rather than what the agent was told.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

static class Target
{
    static readonly SortedDictionary<string, string> state = new SortedDictionary<string, string>();

    static void Set(string key, object value)
    {
        state[key] = ("" + value).Replace("\r", "").Replace("\n", "\\n");
        var lines = new List<string>();
        foreach (var p in state) lines.Add(p.Key + "=" + p.Value);
        try { File.WriteAllLines(Path.Combine(Application.StartupPath, "target.state"), lines.ToArray()); }
        catch (IOException) { }
    }

    static T At<T>(Control parent, T c, int x, int y, int w, int h, string text) where T : Control
    {
        c.SetBounds(x, y, w, h); if (text != null) c.Text = text; parent.Controls.Add(c); return c;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (args.Length > 0 && args[0] == "freeze")   // a program that stops answering
        {
            var frozen = new Form { Text = "Frozen bench", StartPosition = FormStartPosition.Manual, Location = new Point(200, 150), ClientSize = new Size(500, 300) };
            frozen.Shown += delegate { frozen.Update(); System.Threading.Thread.Sleep(120000); Application.Exit(); };
            Application.Run(frozen);
            return;
        }
        var form = new Form { Text = "Box bench", StartPosition = FormStartPosition.Manual, Location = new Point(40, 20), ClientSize = new Size(900, 600), Font = new Font("Segoe UI", 10) };

        At(form, new Label(), 20, 20, 60, 25, "Name");
        var name = At(form, new TextBox { AccessibleName = "Name" }, 90, 18, 240, 28, ""); name.TextChanged += delegate { Set("name", name.Text); };
        At(form, new Label(), 20, 58, 60, 25, "Secret");
        At(form, new TextBox { AccessibleName = "Secret", UseSystemPasswordChar = true }, 90, 56, 240, 28, "dummy-secret");
        var notes = At(form, new TextBox { Multiline = true, AccessibleName = "Notes", AcceptsReturn = true }, 20, 96, 310, 80, ""); notes.TextChanged += delegate { Set("notes", notes.Text); };

        var agree = At(form, new CheckBox(), 20, 190, 150, 28, "I agree"); agree.CheckedChanged += delegate { Set("agree", agree.Checked); };
        var small = At(form, new RadioButton(), 20, 222, 90, 28, "Small"); var large = At(form, new RadioButton(), 120, 222, 90, 28, "Large");
        large.CheckedChanged += delegate { Set("size", large.Checked ? "Large" : "Small"); };
        var colour = At(form, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Colour" }, 20, 260, 200, 28, null);
        colour.Items.AddRange(new object[] { "Red", "Green", "Blue", "Amber", "Violet" }); colour.SelectedIndexChanged += delegate { Set("colour", colour.SelectedItem); };

        var list = At(form, new ListBox { AccessibleName = "Items" }, 360, 18, 180, 200, null);
        for (int i = 1; i <= 120; i++) list.Items.Add("Item " + i);
        list.SelectedIndexChanged += delegate { Set("item", list.SelectedItem); };

        var tabs = At(form, new TabControl(), 560, 18, 320, 200, null);
        var one = new TabPage("General"); var two = new TabPage("Advanced"); tabs.TabPages.Add(one); tabs.TabPages.Add(two);
        var hidden = At(two, new Button(), 20, 20, 160, 34, "Reset counters"); hidden.Click += delegate { Set("reset", "yes"); };

        int saves = 0;
        var save = At(form, new Button(), 20, 310, 120, 36, "Save"); save.Click += delegate { Set("saves", ++saves); };
        At(form, new Button { Enabled = false }, 150, 310, 120, 36, "Publish");
        var wipe = At(form, new Button(), 280, 310, 120, 36, "Delete all"); wipe.Click += delegate { Set("deleted", "yes"); };

        var ask = At(form, new Button(), 420, 310, 150, 36, "Open dialog");
        ask.Click += delegate { Set("answer", MessageBox.Show(form, "Keep the draft?", "Question", MessageBoxButtons.YesNo)); };

        var slow = At(form, new Button(), 590, 310, 130, 36, "Load report");
        slow.Click += delegate
        {
            slow.Enabled = false;
            var later = new Timer { Interval = 2500 };
            later.Tick += delegate { later.Stop(); var ready = At(form, new Button(), 730, 310, 140, 36, "Report ready"); ready.Click += delegate { Set("report", "opened"); }; };
            later.Start();
        };

        var slider = At(form, new TrackBar { Maximum = 100, TickFrequency = 10, AccessibleName = "Volume" }, 20, 360, 300, 45, null);
        slider.ValueChanged += delegate { Set("volume", slider.Value); };

        // Painted by hand: nothing here can be read by name.
        var canvas = At(form, new Panel { BackColor = Color.White }, 360, 370, 300, 110, null);
        canvas.Paint += delegate(object s, PaintEventArgs e)
        {
            e.Graphics.FillEllipse(Brushes.SeaGreen, 30, 30, 50, 50);
            e.Graphics.FillRectangle(Brushes.Firebrick, 200, 30, 50, 50);
        };
        canvas.MouseDown += delegate(object s, MouseEventArgs e) { Set("canvas", e.X > 190 ? "red" : e.X < 90 ? "green" : "none"); };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Rename", null, delegate { Set("menu", "rename"); });
        menu.Items.Add("Duplicate", null, delegate { Set("menu", "duplicate"); });
        var file = At(form, new Label { BorderStyle = BorderStyle.FixedSingle, TextAlign = ContentAlignment.MiddleCenter }, 20, 430, 200, 40, "report.txt");
        file.ContextMenuStrip = menu;

        var scroller = At(form, new Panel { AutoScroll = true, BorderStyle = BorderStyle.FixedSingle }, 690, 370, 190, 110, null);
        for (int i = 1; i <= 20; i++) { int n = i; var b = At(scroller, new Button(), 10, (i - 1) * 36, 140, 32, "Row " + i); b.Click += delegate { Set("row", n); }; }

        var sent = At(form, new ListBox { AccessibleName = "Sent" }, 360, 500, 300, 90, null);
        var message = At(form, new TextBox { AccessibleName = "Message #test" }, 20, 520, 300, 28, "");
        message.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter || message.Text == "") return;
            e.SuppressKeyPress = true; sent.Items.Add(message.Text); Set("sent", message.Text); message.Text = "";
        };

        if (args.Length > 0 && args[0] == "beep")   // plays a tone for a few seconds
        {
            var tone = new System.IO.MemoryStream(); var to = new System.IO.BinaryWriter(tone);
            int samples = 44100 * 6;
            to.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); to.Write(36 + samples * 2); to.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            to.Write(16); to.Write((short)1); to.Write((short)1); to.Write(44100); to.Write(88200); to.Write((short)2); to.Write((short)16);
            to.Write(System.Text.Encoding.ASCII.GetBytes("data")); to.Write(samples * 2);
            for (int i = 0; i < samples; i++) to.Write((short)(6000 * Math.Sin(i * 2 * Math.PI * 440 / 44100)));
            tone.Position = 0;
            var speaker = new Form { Text = "Box beep", StartPosition = FormStartPosition.Manual, Location = new Point(700, 500), ClientSize = new Size(200, 80) };
            speaker.Shown += delegate { new System.Media.SoundPlayer(tone).Play(); };
            Application.Run(speaker);
            return;
        }
        if (args.Length > 0 && args[0] == "late")   // a window that turns up on its own, over the main one
        {
            var late = new Form { Text = "Box surprise", StartPosition = FormStartPosition.Manual, Location = new Point(40, 20), ClientSize = new Size(900, 600), TopMost = true };
            var press = new Button { Text = "Surprise" }; press.SetBounds(200, 200, 500, 300); late.Controls.Add(press);
            press.Click += delegate { Set("surprise", "clicked"); };
            var wait = new Timer { Interval = 7000 };
            wait.Tick += delegate { wait.Stop(); late.Show(); };
            wait.Start();
            var keeper = new ApplicationContext(); late.FormClosed += delegate { keeper.ExitThread(); };
            Application.Run(keeper);
            return;
        }
        if (args.Length > 0 && args[0] == "shift")   // content that changes inside a window that stays put
        {
            var shifting = new Form { Text = "Box shift", StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), ClientSize = new Size(600, 400), BackColor = Color.White };
            var spot = new Button { Text = "Keep the file", BackColor = Color.SeaGreen, ForeColor = Color.White, FlatStyle = FlatStyle.Flat }; spot.SetBounds(200, 150, 200, 80); shifting.Controls.Add(spot);
            spot.Click += delegate { Set("shift", spot.Text); };
            var wait = new Timer { Interval = 5000 };
            wait.Tick += delegate { wait.Stop(); spot.Text = "Erase the file"; spot.BackColor = Color.Firebrick; };
            shifting.Shown += delegate { wait.Start(); };
            Application.Run(shifting);
            return;
        }
        if (args.Length > 0 && args[0] == "toast")   // a notification from Windows
        {
            var icon = new NotifyIcon { Icon = SystemIcons.Information, Visible = true };
            var quit = new Timer { Interval = 6000 };
            quit.Tick += delegate { icon.Visible = false; Application.Exit(); };
            quit.Start();
            icon.ShowBalloonTip(5000, "Box bench", "Download finished " + args[1], ToolTipIcon.Info);
            Application.Run();
            return;
        }
        if (args.Length > 0 && args[0] == "game")   // words and shapes that are only pixels
        {
            var game = new Form { Text = "Box game", StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), ClientSize = new Size(600, 360), BackColor = Color.Black };
            bool started = false, loaded = false;
            var title = new Font("Segoe UI", 20);
            var wait = new Timer { Interval = 3000 };
            wait.Tick += delegate { wait.Stop(); loaded = true; game.Invalidate(); };
            game.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.DrawString("Start new game", title, Brushes.White, 40, 40);
                e.Graphics.DrawString("Quit to desktop", title, Brushes.White, 40, 120);
                if (loaded) { e.Graphics.DrawString("Loading finished", title, Brushes.White, 40, 220); e.Graphics.FillRectangle(Brushes.Lime, 440, 220, 100, 60); }
            };
            game.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (started || e.Y < 30 || e.Y > 100 || e.X < 30 || e.X > 320) return;
                started = true; Set("game", "started"); wait.Start();
            };
            game.Shown += delegate { Set("ready", "yes"); game.Activate(); };
            Application.Run(game);
            return;
        }

        form.Shown += delegate { Set("ready", "yes"); form.Activate(); };
        Application.Run(form);
    }
}
