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
            var sw = Stopwatch.StartNew(); using var speech = new Speech(Engine.Model.Path_);
            o.WriteLine($"backend {speech.Backend}, loaded in {sw.ElapsedMilliseconds} ms");
            sw.Restart(); _ = new System.Windows.Application(); Engine.WarmUp(speech); o.WriteLine($"warmed up in {sw.ElapsedMilliseconds} ms");
            foreach (var f in args[(at + 2)..])
            {
                using var r = new WaveFileReader(f); var b = new byte[r.Length]; int n = r.Read(b); var pcm = new float[n / 2]; for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(b, i * 2) / 32768f;
                var page = new Page(); var live = new List<double>();
                var ses = new Session(p => { var t = Stopwatch.GetTimestamp(); var x = speech.Run(p, set.Words); live.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); return x; },
                    t => Text.Spell(set.CleanUp ? Text.Tidy(t) : t, set.Words), page);
                var run = Task.Run(() => ses.Run()); for (int i = 0; i < pcm.Length; i += 480) { ses.Feed(pcm.AsSpan(i, Math.Min(480, pcm.Length - i))); Thread.Sleep(30); }
                var shown = page.Text; var t1 = Stopwatch.GetTimestamp(); ses.Stop(); run.Wait();
                o.WriteLine($"\n{Path.GetFileName(f)} {pcm.Length / 16000.0:0.0} s\n  live update {live.Order().ElementAt(live.Count / 2):0} ms typical, {live.Order().ElementAt(live.Count * 95 / 100):0} ms at the 95th percentile, {live.Max():0} ms worst, {live.Count} updates\n  final text {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms after stopping\n  LIVE  {shown}\n  FINAL {page.Text}");
            }
            return 0;
        }
        catch (Exception e) { o.WriteLine(e); return 1; }
    }

    /// voicekey --picture out.png  draws the settings window and the meter without showing them on screen.
    public static int Picture(string file)
    {
        _ = new System.Windows.Application { ThemeMode = System.Windows.ThemeMode.System, ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        var e = new Engine();
        void Save(System.Windows.Window w, string to)
        {
            w.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; w.ShowActivated = false; w.ShowInTaskbar = false; w.Left = -4000; w.Top = 0; w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var c = (System.Windows.FrameworkElement)w.Content; var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(c.ActualWidth * 2), (int)(c.ActualHeight * 2), 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
            var back = new System.Windows.Media.DrawingVisual(); using (var d = back.RenderOpen()) d.DrawRectangle(System.Windows.SystemParameters.HighContrast ? null : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 32, 32)), null, new(0, 0, c.ActualWidth, c.ActualHeight));
            b.Render(back); b.Render(c); var p = new System.Windows.Media.Imaging.PngBitmapEncoder(); p.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(to); p.Save(f); w.Close();
        }
        Save(new SettingsWindow(e), file); e.Pretend(); Save(new Overlay(e), Path.ChangeExtension(file, ".meter.png"));
        return 0;
    }
}
