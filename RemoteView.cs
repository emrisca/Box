// Watching Box from a phone or another computer: the picture, what the agent is doing, Take over, Stop and
// answering its questions. Nothing else: there is no way to click or type in Box from here.
// It listens on this PC's Tailscale address only, so only your own devices can reach it and the traffic is
// encrypted by Tailscale. Every request needs the key in your link. Off until you turn it on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Message = System.Collections.Generic.Dictionary<string, object>;

class RemoteView : IDisposable
{
    public const int Port = 47800;

    readonly TcpListener listener;
    readonly string keyHash;
    readonly Func<byte[]> picture;
    readonly Func<Message> state;
    readonly Action<string, string> act;
    byte[] last; DateTime lastAt;
    int wrong, open; DateTime lockedUntil;
    volatile bool closed;

    // This PC's address on your tailnet, or null when Tailscale is not running.
    public static IPAddress Address()
    {
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up || (card.Name + " " + card.Description).IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) < 0) continue;
            foreach (var a in card.GetIPProperties().UnicastAddresses)
            {
                var b = a.Address.GetAddressBytes();
                if (b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] < 128) return a.Address;
            }
        }
        return null;
    }

    public static string NewKey()
    {
        var bytes = new byte[24];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    // Only this is kept, so nothing that reads your settings learns the key.
    public static string Hash(string key) { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(key))); }

    // The key travels after #, which browsers never send to the server or keep in its address logs.
    public static string Link(IPAddress address, string key) { return "http://" + address + ":" + Port + "/#" + key; }

    public RemoteView(IPAddress address, int port, string keyHash, Func<byte[]> picture, Func<Message> state, Action<string, string> act)
    {
        this.keyHash = keyHash; this.picture = picture; this.state = state; this.act = act;
        listener = new TcpListener(address, port);
        listener.Start();
        new Thread(Accept) { IsBackground = true }.Start();
    }

    public int Listening { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

    public void Dispose() { closed = true; listener.Stop(); }

    void Accept()
    {
        while (!closed)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (Exception) { if (closed) return; Thread.Sleep(500); continue; }
            if (Interlocked.Increment(ref open) > 8) { Interlocked.Decrement(ref open); client.Close(); continue; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { using (client) Serve(client); }
                catch (Exception) { }   // a phone that went away
                finally { Interlocked.Decrement(ref open); }
            });
        }
    }

    void Serve(TcpClient client)
    {
        client.ReceiveTimeout = client.SendTimeout = 5000;
        var stream = client.GetStream();
        var head = new StringBuilder();
        while (!head.ToString().EndsWith("\r\n\r\n"))
        {
            int b = stream.ReadByte();
            if (b < 0 || head.Length > 8000) return;
            head.Append((char)b);
        }
        var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        var first = lines[0].Split(' ');
        if (first.Length < 2) return;
        string method = first[0], path = first[1].Split('?')[0];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line.Substring(0, colon)] = line.Substring(colon + 1).Trim();
        }
        // The body is read before anything is answered: closing with some of it unread would cut the reply off.
        var body = new byte[0];
        string length;
        if (headers.TryGetValue("Content-Length", out length))
        {
            int count;
            if (!int.TryParse(length, out count) || count < 0 || count > 6000) return;
            body = new byte[count];
            for (int have = 0, got; have < count; have += got) if ((got = stream.Read(body, have, count - have)) <= 0) return;
        }
        if (method == "GET" && path == "/") { Reply(stream, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page)); return; }
        string key;
        if (DateTime.Now < lockedUntil) { Reply(stream, "429 Too Many Requests", "text/plain", Encoding.UTF8.GetBytes("Too many wrong keys. Wait a minute.")); return; }
        if (!headers.TryGetValue("X-Box-Key", out key) || Hash(key) != keyHash)
        {
            if (Interlocked.Increment(ref wrong) >= 10) { lockedUntil = DateTime.Now.AddMinutes(1); wrong = 0; }
            Reply(stream, "403 Forbidden", "text/plain", Encoding.UTF8.GetBytes("Wrong key"));
            return;
        }
        if (method == "GET" && path == "/state") { Reply(stream, "200 OK", "application/json", Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(state()))); return; }
        if (method == "GET" && path == "/picture")
        {
            lock (listener)
                if (last == null || (DateTime.Now - lastAt).TotalMilliseconds > 700) { var seen = picture(); if (seen != null) { last = seen; lastAt = DateTime.Now; } }
            if (last == null) Reply(stream, "204 No Content", "text/plain", new byte[0]);
            else Reply(stream, "200 OK", "image/png", last);
            return;
        }
        if (method == "POST" && path == "/act")
        {
            var asked = new JavaScriptSerializer().Deserialize<Message>(Encoding.UTF8.GetString(body));
            string what = asked.ContainsKey("do") ? "" + asked["do"] : "";
            if (" takeover handback stop allow answer approve deny ".IndexOf(" " + what + " ") < 0 || what == "") { Reply(stream, "400 Bad Request", "text/plain", new byte[0]); return; }
            act(what, asked.ContainsKey("text") ? "" + asked["text"] : "");
            Reply(stream, "200 OK", "text/plain", new byte[0]);
            return;
        }
        Reply(stream, "404 Not Found", "text/plain", new byte[0]);
    }

    static void Reply(Stream to, string status, string type, byte[] body)
    {
        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length
            + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nConnection: close\r\n\r\n");
        to.Write(head, 0, head.Length);
        to.Write(body, 0, body.Length);
    }

    const string Page = @"<!doctype html><html lang='en'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>Box</title>
<style>body{margin:0;background:#0c0c0e;color:#eee;font:16px/1.4 system-ui,sans-serif}main{max-width:900px;margin:0 auto;padding:12px}
img{width:100%;border-radius:8px;background:#1a1a1e;min-height:180px}#state{display:flex;gap:8px;align-items:center;margin:10px 0;font-weight:600}
button{font:inherit;padding:12px 16px;border-radius:8px;border:1px solid #333;background:#1c1c20;color:#eee}.row{display:flex;gap:8px;flex-wrap:wrap}.row button{flex:1}
#ask{display:none;border:1px solid #e0a030;border-radius:8px;padding:12px;margin:12px 0}textarea{width:100%;box-sizing:border-box;font:inherit;background:#1c1c20;color:#eee;border:1px solid #333;border-radius:8px;padding:8px}
small{color:#999}</style>
<main><img id='shot' alt='The Box desktop'><div id='state'>Connecting</div>
<div class='row'><button id='take'>Take over</button><button id='stop'>Stop</button></div>
<div id='risk' style='display:none;border:1px solid #e05050;border-radius:8px;padding:12px;margin:12px 0'><b>The agent wants to do this. Allow it?</b><div id='what' style='margin:6px 0'></div><div class='row'><button id='deny'>Deny</button><button id='ok'>Allow</button></div></div>
<div id='ask'><div id='question'></div><div id='choices' class='row' style='margin-top:8px'></div><small>Never type a password here.</small></div>
<p><small>Watching only: clicking and typing happen on the PC.</small></p></main>
<script>
const key=location.hash.slice(1), $=id=>document.getElementById(id); let s={}, shown='';
const get=(p,o={})=>fetch(p,{...o,headers:{'X-Box-Key':key}});
const send=(d,text)=>get('/act',{method:'POST',body:JSON.stringify({do:d,text})}).then(tick);
$('take').onclick=()=>send(s.paused?'handback':'takeover');
$('stop').onclick=()=>send(s.stopped?'allow':'stop');
$('deny').onclick=()=>send('deny',s.confirm); $('ok').onclick=()=>send('approve',s.confirm);
async function tick(){
 try{const r=await get('/state'); if(!r.ok){$('state').textContent=r.status==403?'This link is not valid any more. Make a new one on the PC.':await r.text();return}
  s=await r.json(); $('state').textContent=s.waitingOnPc?'Waiting for an answer on the PC':s.doing; $('risk').style.display=s.confirm?'block':'none'; $('what').textContent=s.confirm||''; $('take').textContent=s.paused?'Hand back':'Take over'; $('stop').textContent=s.stopped?'Allow':'Stop';
  const q=s.question||''; $('ask').style.display=q?'block':'none';
  if(q!==shown){shown=q; $('question').textContent=q; const c=$('choices'); c.textContent='';
   if(s.choices&&s.choices.length) for(const w of s.choices){const b=document.createElement('button');b.textContent=w;b.onclick=()=>send('answer',w);c.append(b)}
   else if(q){const t=document.createElement('textarea'),b=document.createElement('button');b.textContent='Send';b.onclick=()=>{if(t.value.trim())send('answer',t.value.trim())};c.append(t,b)}}
 }catch(e){$('state').textContent='Cannot reach the PC. Is Box open and Tailscale on?'}
}
async function look(){
 if(!document.hidden) try{const r=await get('/picture'); if(r.status==200){const old=$('shot').src; $('shot').src=URL.createObjectURL(await r.blob()); if(old) URL.revokeObjectURL(old)}}catch(e){}
 setTimeout(look,1200);
}
setInterval(()=>{if(!document.hidden)tick()},1500); tick(); look();
</script></html>";
}
