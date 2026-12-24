using System.Diagnostics;
using System.IO;
using NAudio.Wave;
namespace Voicekey;

/// voicekey --selftest out.txt file.wav ...  runs real models on this PC and writes how long each step took.
static class SelfTest
{
    sealed class Page : IKeys { public string Text = ""; public bool Edit(int n, string t) { var e = new System.Globalization.StringInfo(Text); int k = e.LengthInTextElements - n; Text = (k <= 0 ? "" : e.SubstringByTextElements(0, k)) + t; return true; } }
    public static int Run(string[] args)
    {
        var at = Array.IndexOf(args, "--selftest"); using var o = new StreamWriter(args[at + 1]) { AutoFlush = true };
        try
        {
            var set = Settings.Load();
            Speech.Init(Path.Combine(AppContext.BaseDirectory, "native"));
            var sw = Stopwatch.StartNew(); using var fast = new Speech(Engine.Fast.Path_); using var careful = new Speech(Engine.Careful.Path_);
            o.WriteLine($"backend {fast.Backend}, loaded in {sw.ElapsedMilliseconds} ms");
            foreach (var s in new[] { 1, 4, 12, 24 }) fast.Run(new float[s * 16000], []); careful.Run(new float[64000], []);
            var cleaner = new Cleaner(Engine.CleanModel, () => set.Words); o.WriteLine($"cleanup {cleaner.Check().Result}, warm {cleaner.Warm().Result}");
            foreach (var f in args[(at + 2)..])
            {
                using var r = new WaveFileReader(f); var b = new byte[r.Length]; int n = r.Read(b); var pcm = new float[n / 2]; for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(b, i * 2) / 32768f;
                var page = new Page(); var live = new List<double>(); double cms = 0, lms = 0;
                var ses = new Session(p => { var t = Stopwatch.GetTimestamp(); var x = fast.Run(p, set.Words); live.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); return x; },
                    p => { var t = Stopwatch.GetTimestamp(); var x = careful.Run(p, set.Words); cms = Stopwatch.GetElapsedTime(t).TotalMilliseconds; return x; },
                    async (x, c) => { var t = Stopwatch.GetTimestamp(); var y = await cleaner.Clean(x, c); lms = Stopwatch.GetElapsedTime(t).TotalMilliseconds; return y; }, page);
                var run = Task.Run(() => ses.Run()); for (int i = 0; i < pcm.Length; i += 480) { ses.Feed(pcm.AsSpan(i, Math.Min(480, pcm.Length - i))); Thread.Sleep(30); }
                var shown = page.Text; var t1 = Stopwatch.GetTimestamp(); ses.Stop(); run.Wait();
                o.WriteLine($"\n{Path.GetFileName(f)} {pcm.Length / 16000.0:0.0} s\n  live update {live.Order().ElementAt(live.Count / 2):0} ms typical, {live.Max():0} ms worst, {live.Count} updates\n  careful {cms:0} ms, cleanup {lms:0} ms, all done {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms after stopping\n  LIVE  {shown}\n  FINAL {page.Text}");
            }
            return 0;
        }
        catch (Exception e) { o.WriteLine(e); return 1; }
    }
}
