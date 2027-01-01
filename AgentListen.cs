// Hearing what the second desktop plays: record a few seconds to a file, or wait for sound to start or stop.
using System;
using System.IO;
using System.Text;
using System.Threading;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    const float Audible = 0.004f;

    // The loudest sample in 32 bit float audio.
    public static float Peak(byte[] audio)
    {
        float peak = 0;
        for (int i = 0; i + 4 <= audio.Length; i += 4) peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(audio, i)));
        return peak;
    }

    static byte[] Record(int milliseconds)
    {
        var heard = new MemoryStream();
        Exception failed = null;
        // on a thread of its own: the audio interfaces want one that is not the helper's
        var thread = new Thread(delegate()
        {
            try { var clock = System.Diagnostics.Stopwatch.StartNew(); Sound.Capture(heard, delegate { return clock.ElapsedMilliseconds < milliseconds; }); }
            catch (Exception e) { failed = e; }
        }) { IsBackground = true };
        thread.Start();
        if (!thread.Join(milliseconds + 5000) || failed != null) throw new Exception("could not listen: " + (failed == null ? "no answer from the sound device" : failed.Message));
        return heard.ToArray();
    }

    // 16 bit stereo, which every player opens.
    public static byte[] Wav(byte[] floats)
    {
        int samples = floats.Length / 4;
        var file = new MemoryStream();
        var to = new BinaryWriter(file);
        to.Write(Encoding.ASCII.GetBytes("RIFF")); to.Write(36 + samples * 2); to.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        to.Write(16); to.Write((short)1); to.Write((short)2); to.Write(48000); to.Write(48000 * 4); to.Write((short)4); to.Write((short)16);
        to.Write(Encoding.ASCII.GetBytes("data")); to.Write(samples * 2);
        for (int i = 0; i < samples; i++) to.Write((short)(Math.Max(-1, Math.Min(1, BitConverter.ToSingle(floats, i * 4))) * 32767));
        to.Flush();
        return file.ToArray();
    }

    public static Message Listen(Message m)
    {
        int seconds = Agent.Text(m, "seconds") == "" ? 5 : Math.Max(1, Math.Min(Agent.Number(m, "seconds"), 60));
        var audio = Record(seconds * 1000);
        float peak = Peak(audio);
        var said = peak < Audible ? "Nothing was playing in those " + seconds + " seconds." : "Sound was playing (loudest " + (int)Math.Round(peak * 100) + "% of full).";
        if (Agent.Text(m, "save") != "" && peak >= Audible)
        {
            DropBox.Make();
            var name = Path.GetFileNameWithoutExtension(Path.GetFileName(Agent.Text(m, "save"))) + ".wav";
            var path = Path.Combine(DropBox.Out, name);
            File.WriteAllBytes(path, Wav(audio));
            said += " Saved to " + path;
        }
        return new Message { { "ok", true }, { "text", said } };
    }

    public static void WaitForSound(bool gone, int seconds)
    {
        var until = DateTime.Now.AddSeconds(seconds);
        do
        {
            // silence has to last a little to count
            if ((Peak(Record(gone ? 1500 : 250)) >= Audible) != gone) return;
        }
        while (DateTime.Now < until);
        throw new Exception("it did not happen within " + seconds + " seconds");
    }
}
