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
            sw.Restart(); _ = new System.Windows.Application(); using var cutter = Engine.LoadCutter(); Engine.WarmUp(speech); o.WriteLine($"warmed up in {sw.ElapsedMilliseconds} ms");
            foreach (var f in args[(at + 2)..])
            {
                using var r = new WaveFileReader(f); var b = new byte[r.Length]; int n = r.Read(b); var pcm = new float[n / 2]; for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(b, i * 2) / 32768f;
                var page = new Page(); var live = new List<double>();
                var ses = new Session(p => { var t = Stopwatch.GetTimestamp(); var x = speech.Run(p, set.Words); live.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); return x; },
                    t => Text.Spell(set.CleanUp ? cutter.Clean(Text.Tidy(t)) : t, set.Words), page);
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

    [System.Runtime.InteropServices.DllImport("user32")] static extern void keybd_event(byte vk, byte scan, int flags, nint extra);
    [System.Runtime.InteropServices.DllImport("user32")] static extern nint GetForegroundWindow();

    /// voicekey --typetest out.txt  types into a window of its own with real keystrokes and checks what arrived.
    public static int Typing(string file)
    {
        using var o = new StreamWriter(file) { AutoFlush = true }; int bad = 0;
        void Is(bool ok, string what) { o.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        var box = new System.Windows.Controls.TextBox { AcceptsReturn = true }; var w = new System.Windows.Window { Content = box, Width = 500, Height = 300, Topmost = true };
        w.Loaded += async (_, _) =>
        {
            try
            {
                w.Activate(); box.Focus(); await Task.Delay(1000);
                using (var cut = Engine.LoadCutter()) { var c = cut.Clean("Move the meeting to Thursday, no wait, Friday at 3 PM."); Is(c == "Move the meeting to Friday at 3 PM.", "the cleanup model runs inside the app: " + c); }
                Is(GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(w).Handle, "the test window has the keyboard");
                var hooks = new Hooks { Key = () => 0xA3 }; int toggles = 0, touches = 0; hooks.Gesture.Confirm = () => Interlocked.Increment(ref toggles); hooks.Touched += () => Interlocked.Increment(ref touches); hooks.Start(); await Task.Delay(500);

                var keys = new Keyboard(); var t = new Typist(keys);
                foreach (var s in new[] { "Move it to", "Move it to Thursday", "Move it to Friday.", "Move it to Friday. The caf\u00e9 is \"open\" \ud83d\udc4d at 3 PM.", "Move it to Friday; the caf\u00e9 opens at 3.", string.Join(" ", Enumerable.Range(1, 200)) })
                {
                    var at = Stopwatch.GetTimestamp(); await Task.Run(() => t.Final(s)); while (box.Text != s && Stopwatch.GetElapsedTime(at).TotalSeconds < 10) await Task.Delay(20); var took = Stopwatch.GetElapsedTime(at).TotalMilliseconds; await Task.Delay(200);
                    Is(box.Text == s, $"typed in {took:0} ms: {(s.Length > 60 ? s[..60] + "..." : s)}" + (box.Text == s ? "" : $"   got: {box.Text}"));
                }
                Is(touches == 0 && toggles == 0, "our own keystrokes are not mistaken for the user's");
                var held = box.Text; keybd_event(0xA3, 0x1D, 1, 0); keybd_event(0xA3, 0x1D, 3, 0); await Task.Delay(700);
                Is(toggles == 0, "a single tap of the dictation key does nothing");
                keybd_event(0xA3, 0x1D, 1, 0); await Task.Delay(500);
                Is(toggles == 1, "holding it starts dictation");
                var add = held + " more"; await Task.Run(() => t.Final(add)); await Task.Delay(400);
                Is(box.Text == add, "text is typed normally while Right Ctrl is held down"); held = box.Text;
                keybd_event(0xA3, 0x1D, 3, 0); await Task.Delay(100);
                keybd_event(0x42, 0x30, 0, 0); keybd_event(0x42, 0x30, 2, 0); await Task.Delay(300);
                Is(touches == 1 && box.Text == held + "b", $"a key the user presses is noticed and still typed ({touches}, {(box.Text == held + "b" ? "b" : box.Text[^Math.Min(12, box.Text.Length)..])})");
                keys.Release(); held = box.Text; await Task.Run(() => t.Final("gone")); await Task.Delay(200);
                Is(t.Broken && box.Text == held, "nothing is typed after the user takes over");
            }
            catch (Exception e) { Is(false, e.ToString()); }
            app.Shutdown();
        };
        app.Run(w); o.WriteLine($"{bad} failed"); return bad;
    }
}
