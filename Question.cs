// "ask_user": the agent asks you something and waits for the answer. The window sits on your desktop without
// taking the keyboard, so what you are typing elsewhere cannot answer it by accident.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class Question : Form
{
    public const string Caption = "Box asks";
    public string Words; public List<string> Choices;
    public readonly ManualResetEvent Settled = new ManualResetEvent(false);
    public volatile string Answer;   // null while open, and when closed without an answer

    [StructLayout(LayoutKind.Sequential)] struct Flash { public int size; public IntPtr window; public int flags, count, rate; }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Flash info);
    protected override bool ShowWithoutActivation { get { return true; } }

    Question(string question, List<string> choices)
    {
        float scale; using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96;
        Func<int, int> px = delegate(int v) { return (int)(v * scale); };
        Text = Caption; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Gdi(Theme.Now.Back); ForeColor = Theme.Gdi(Theme.Now.Fore); Font = new Font("Segoe UI", 10);
        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(px(20), px(16), px(20), px(16)) };
        stack.Controls.Add(new Label { Text = "Your agent is asking", AutoSize = true, Font = new Font("Segoe UI", 12, FontStyle.Bold), Margin = new Padding(0, 0, 0, px(8)) });
        stack.Controls.Add(new Label { Text = question.Length > 600 ? question.Substring(0, 600) + "..." : question, AutoSize = true, MaximumSize = new Size(px(420), 0), Margin = new Padding(0, 0, 0, px(12)) });
        Func<string, Button> button = delegate(string words)
        {
            var b = new Button { Text = words, Width = px(420), AutoSize = true, MinimumSize = new Size(px(420), px(34)), FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 0, px(6)), UseMnemonic = false };
            stack.Controls.Add(b);
            return b;
        };
        if (choices.Count > 0)
            foreach (string choice in choices) { string said = choice; button(said).Click += delegate { Reply(said); }; }
        else
        {
            var box = new TextBox { Width = px(420), Multiline = true, Height = px(60), BackColor = Theme.Gdi(Theme.Now.Card), ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, px(8)) };
            stack.Controls.Add(box);
            button("Send").Click += delegate { if (box.Text.Trim() != "") Reply(box.Text.Trim()); };
        }
        stack.Controls.Add(new Label { Text = "Never type a password here. Sign in inside Box yourself.", AutoSize = true, ForeColor = Theme.Gdi(Theme.Now.Dim), Margin = new Padding(0, px(4), 0, 0) });
        Controls.Add(stack);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Load += delegate { var area = Screen.PrimaryScreen.WorkingArea; Location = new Point(area.Right - Width - px(16), area.Bottom - Height - px(16)); };
        Shown += delegate
        {
            var flash = new Flash { size = Marshal.SizeOf(typeof(Flash)), window = Handle, flags = 3 | 12, count = 5 };
            FlashWindowEx(ref flash);
        };
        FormClosed += delegate { Settled.Set(); };
    }

    void Reply(string words) { Answer = words; Close(); }

    // An answer from elsewhere, as from the phone viewer.
    public void From(string words) { try { if (IsHandleCreated) BeginInvoke(new Action(delegate { Reply(words); })); } catch (InvalidOperationException) { } }

    // Closes it from any thread, as when you stop the agent.
    public void Withdraw() { try { if (IsHandleCreated) BeginInvoke(new Action(Close)); } catch (InvalidOperationException) { } }

    // On a thread of its own, so nothing else has to wait while it is open.
    public static Question Open(string question, List<string> choices)
    {
        Question window = null;
        var ready = new ManualResetEvent(false);
        var thread = new Thread(delegate()
        {
            window = new Question(question, choices);
            window.HandleCreated += delegate { ready.Set(); };
            Application.Run(window);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.WaitOne(10000);
        if (window != null) { window.Words = question; window.Choices = choices; }
        return window;
    }
}
