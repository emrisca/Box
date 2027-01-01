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
