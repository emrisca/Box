// The first-run walkthrough on the Set up tab: one step at a time, ending with an agent doing something in Box.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Message = System.Collections.Generic.Dictionary<string, object>;

static class Guide
{
    // What every agent is told when it connects.
    public const string ForAgents = @"Box is a second Windows desktop with its own mouse and keyboard, which you drive while the user keeps theirs. Call done when the task is finished.
Looking, cheapest first: read_screen lists the controls (click them by ref or name); read_text gives a whole web page or document, and find narrows it; read_picture reads words that are only pixels, as in games and images; screenshot is for what none of those can tell you, such as pictures and cards.
Acting: click name and type name need no look first. steps does several things in one call, and fill does a whole form. After an action, wait for something to be there with wait_for (window or text for apps and pages, seen or color for games) instead of sleeping; loaded: true waits for the screen to settle.
Fast things: anything that changes faster than you can look (games, popups, countdowns) is for watch, not for screenshots; set the rules once and check now and then.
Learning: when open lists saved scripts for an app or site, run one instead of doing it by hand. After doing by hand a task that may come up again, save it with script do: save, from: ""done"" and a success test; if a script stops working, mend the step with do: fix. notes holds facts, scripts hold how-to. picture saves an icon or card to find by sight.
Shortcuts: open with read: true returns a page's text. To open a web address in a certain browser pass it as arguments. settings, apps, set_wallpaper and download replace clicking through windows.
Positions are pixels of the full screenshot, and change if a window or the Box desktop is resized: look again after that.
Use ask_user when only the user can decide or sign in, notes to remember what you learn about a program, and status when something is refused or a tool is missing. If Box is not available, try start_box. If the user takes over or stops you, wait and do not work around it.";

    public enum Step { Desktop, Password, AgentMode, Connect, Show, Done }

    public static Step Next(bool desktop, bool passwordBlocked, bool agent, string progress)
    {
        if (!desktop) return Step.Desktop;
        if (passwordBlocked) return Step.Password;
        if (!agent) return Step.AgentMode;
        if (progress.IndexOf("copied", StringComparison.Ordinal) < 0) return Step.Connect;
        return progress.IndexOf("shown", StringComparison.Ordinal) < 0 ? Step.Show : Step.Done;
    }

    // Does what an agent would: waits for Box, opens Notepad there and types. Runs through the same MCP door.
    // Returns what to tell the user; say is called as it goes.
    public static string Demo(string exe, Action<string> say)
    {
        var start = new ProcessStartInfo(exe, "mcp") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        using (var agent = Process.Start(start))
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            int id = 0;
            Func<string, Message, string> call = delegate(string tool, Message arguments)
            {
                var line = json.Serialize(new Message { { "jsonrpc", "2.0" }, { "id", ++id }, { "method", "tools/call" }, { "params", new Message { { "name", tool }, { "arguments", arguments } } } }) + "\n";
                var bytes = Encoding.UTF8.GetBytes(line);
                agent.StandardInput.BaseStream.Write(bytes, 0, bytes.Length); agent.StandardInput.BaseStream.Flush();
                var reply = agent.StandardOutput.ReadLine();
                if (reply == null) throw new IOException("the connection closed");
                var result = (Message)json.Deserialize<Message>(reply)["result"];
                var first = (Message)((System.Collections.IList)result["content"])[0];
                var said = first.ContainsKey("text") ? "" + first["text"] : "";
                if (result["isError"].Equals(true)) throw new Exception(said);
                return said;
            };
            try
            {
                say("Waiting for Box to sign in. Answer Windows if it asks.");
                for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(2000))
                {
                    try { if (call("list_windows", new Message()).IndexOf("settling", StringComparison.Ordinal) < 0) break; }
                    catch (Exception) { if (clock.Elapsed.TotalSeconds > 120) throw; }
                }
                say("Watch the Box window.");
                call("open", new Message { { "target", "notepad.exe" }, { "note", "Opening Notepad" } });
                call("type", new Message { { "text", "Hello! This was typed by an agent inside Box, while your own mouse and keyboard stayed yours." }, { "note", "Saying hello" } });
                call("done", new Message { { "message", "That was the demo." } });
                return "That was an agent working in Box. You are all set.";
            }
            finally { try { agent.Kill(); } catch (InvalidOperationException) { } }
        }
    }
}
