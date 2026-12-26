using System.Diagnostics;
using System.IO;
using NAudio.Wave;
namespace Voicekey;

/// voicekey --selftest out.txt file.wav ...  runs real models on this PC and writes how long each step took.
static class SelfTest
{
    sealed class Page : IKeys
    {
        public string Text = ""; public int Deleted; int _at; public bool Arrows => true; public double KeyTime => 0.5;
        public bool Do(IReadOnlyList<Step> steps)
        {
            foreach (var s in steps) switch (s.Move)
            {
                case Move.Left: _at -= s.Count; break;
                case Move.Right: _at += s.Count; break;
                case Move.Back: Text = Text.Remove(_at - s.Count, s.Count); _at -= s.Count; Deleted += s.Count; break;
                case Move.Type: Text = Text.Insert(_at, s.Text); _at += s.Text.Length; break;
            }
            return true;
        }
    }
    /// The threads that worked during the wait, and the library each one started in.
    static string Busy(int ms)
    {
        static Dictionary<int, (double Ms, nint At)> Look() { using var p = Process.GetCurrentProcess(); var d = new Dictionary<int, (double, nint)>(); foreach (ProcessThread t in p.Threads) try { d[t.Id] = (t.TotalProcessorTime.TotalMilliseconds, Began(t.Id)); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } return d; }
        var a = Look(); Thread.Sleep(ms); var b = Look(); using var me = Process.GetCurrentProcess(); var mods = me.Modules.Cast<ProcessModule>().ToArray();
        var hot = b.Select(x => (Ms: x.Value.Ms - (a.TryGetValue(x.Key, out var y) ? y.Ms : 0), x.Value.At)).Where(x => x.Ms > 20).OrderByDescending(x => x.Ms).Take(5)
            .Select(x => $"{x.Ms:0} ms in {mods.FirstOrDefault(m => x.At >= m.BaseAddress && x.At < m.BaseAddress + m.ModuleMemorySize)?.ModuleName ?? "?"}");
        return "busy threads: " + (hot.Any() ? string.Join(", ", hot) : "none");
    }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern nint OpenThread(int access, bool inherit, int id);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [System.Runtime.InteropServices.DllImport("ntdll")] static extern int NtQueryInformationThread(nint h, int what, out nint start, int size, nint got);
    static nint Began(int id) { var h = OpenThread(0x40, false, id); if (h == 0) return 0; NtQueryInformationThread(h, 9, out var at, nint.Size, 0); CloseHandle(h); return at; }
    static string Side(Process? p) { try { p!.Refresh(); return $"; helper {p.TotalProcessorTime.TotalSeconds:0.0} s, {p.WorkingSet64 >> 20} MB"; } catch (Exception e) when (e is InvalidOperationException or NullReferenceException or System.ComponentModel.Win32Exception) { return "; helper closed"; } }
    static string Use(ref TimeSpan cpu) { using var p = Process.GetCurrentProcess(); var now = p.TotalProcessorTime; var d = now - cpu; cpu = now; return $"{d.TotalSeconds:0.0} s of processor time, {p.WorkingSet64 >> 20} MB in memory, {p.PrivateMemorySize64 >> 20} MB reserved"; }
    public static int Run(string[] args)
    {
        var at = Array.IndexOf(args, "--selftest"); using var o = new StreamWriter(args[at + 1]) { AutoFlush = true };
        try
        {
            var set = Settings.Load();
            var cpu = TimeSpan.Zero; var sw = Stopwatch.StartNew();
            var model = new Model(Engine.OpenHelper, x => o.WriteLine("  " + x)); var hold = model.Use(); var speech = model.Get(); Process? side = Process.GetProcessesByName("Voicekey").FirstOrDefault(x => x.Id != Environment.ProcessId && x.StartTime > Process.GetCurrentProcess().StartTime);
            sw.Restart(); _ = new System.Windows.Application(); using var cutter = Engine.LoadCutter(); Dictation.WarmUp(speech, Engine.Warmup()); o.WriteLine($"warmed up in {sw.ElapsedMilliseconds} ms, {Use(ref cpu)}{Side(side)}");
            foreach (var f in args[(at + 2)..])
            {
                using var r = new WaveFileReader(f); var b = new byte[r.Length]; int n = r.Read(b); var pcm = new float[n / 2]; for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(b, i * 2) / 32768f;
                var page = new Page(); var live = new List<double>();
                var ses = new Session(p => { var t = Stopwatch.GetTimestamp(); var x = speech.Run(p, set.Words); live.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); return x; },
                    t => Text.Spell(set.CleanUp ? cutter.Clean(Text.Tidy(t)) : t, set.Words), page);
                var run = Task.Run(() => ses.Run()); for (int i = 0; i < pcm.Length; i += 480) { ses.Feed(pcm.AsSpan(i, Math.Min(480, pcm.Length - i))); Thread.Sleep(30); }
                var shown = page.Text; int del = page.Deleted; var t1 = Stopwatch.GetTimestamp(); ses.Stop(); run.Wait();
                o.WriteLine($"\n{Path.GetFileName(f)} {pcm.Length / 16000.0:0.0} s\n  live update {live.Order().ElementAt(live.Count / 2):0} ms typical, {live.Order().ElementAt(live.Count * 95 / 100):0} ms at the 95th percentile, {live.Max():0} ms worst, {live.Count} updates, {Use(ref cpu)}{Side(side)}\n  final text {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms after stopping, {page.Deleted - del} characters deleted\n  LIVE  {shown}\n  FINAL {page.Text}");
            }
            hold.Dispose(); Use(ref cpu); o.WriteLine($"\nresting: {Busy(3000)}, {Use(ref cpu)}{Side(side)}");
            model.Free(); o.WriteLine($"after unloading: {Busy(6000)}, {Use(ref cpu)}{Side(side)}");
            using (model.Use()) { sw.Restart(); var pcm = new float[48000]; new Random(1).NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan(0, 1))); model.Get().Run(pcm, []); o.WriteLine($"back and answering in {sw.ElapsedMilliseconds} ms"); }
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
        Save(new SettingsWindow(e), file); e.Talk.Pretend(); Save(new Overlay(e), Path.ChangeExtension(file, ".meter.png"));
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
                var hooks = new Hooks(new Gesture()) { Key = () => 0xA3 }; int toggles = 0, touches = 0; hooks.Gesture.Confirm = () => Interlocked.Increment(ref toggles); hooks.Touched += () => Interlocked.Increment(ref touches); hooks.Start(); await Task.Delay(500);

                var keys = new Keyboard(); var t = new Typist(keys);
                string story = string.Join(" ", Enumerable.Repeat("we talked about the plan for next week and who brings what", 6));
                foreach (var s in new[] { "Move it to", "Move it to Thursday", "Move it to Friday.", "Move it to Friday. The caf\u00e9 is \"open\" \ud83d\udc4d at 3 PM.", "Move it to Friday; the caf\u00e9 opens at 3.", string.Join(" ", Enumerable.Range(1, 200)), "Hey caf\u00e9 \ud83d\udc4d " + story + ".", "Hi, caf\u00e9 \ud83d\udc4d " + story.Replace("next week and", "next month, and") + "!" })
                {
                    var at = Stopwatch.GetTimestamp(); await Task.Run(() => t.Final(s)); while (box.Text != s && Stopwatch.GetElapsedTime(at).TotalSeconds < 10) await Task.Delay(20); var took = Stopwatch.GetElapsedTime(at).TotalMilliseconds; await Task.Delay(200);
                    Is(box.Text == s, $"typed in {took:0} ms: {(s.Length > 60 ? s[..60] + "..." : s)}" + (box.Text == s ? "" : Off(box.Text, s)));
                }
                o.WriteLine($"one key press takes {keys.KeyTime:0.000} ms here");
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
            try { w.Topmost = false; await Browser(Is); } catch (Exception e) { Is(false, e.ToString()); }
            app.Shutdown();
        };
        app.Run(w); o.WriteLine($"{bad} failed"); return bad;
    }

    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowTextW(nint h, char[] s, int n);
    static string Off(string got, string want) { int i = Text.CommonPrefix(got, want); return $"   {got.Length} characters, want {want.Length}; from {i}: got [{got[i..Math.Min(got.Length, i + 60)]}] want [{want[i..Math.Min(want.Length, i + 60)]}]"; }
    static string Title() { var c = new char[1024]; return new string(c, 0, GetWindowTextW(GetForegroundWindow(), c, c.Length)); }

    /// The same edits in Edge: a plain text box, and the rich kind that chat apps use. The page shows its text in its title.
    static async Task Browser(Action<bool, string> Is)
    {
        var edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.FirstOrDefault(File.Exists);
        if (edge is null) { Is(true, "no Edge here, browser check left out"); return; }
        foreach (var (kind, tag) in new[] { ("text box", "<textarea id=x rows=12 cols=70></textarea>"), ("rich text box", "<div id=x contenteditable style='width:600px;height:300px'></div>") })
        {
            var dir = Directory.CreateTempSubdirectory("vk").FullName; var page = Path.Combine(dir, "p.html");
            File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>[]</title>" + tag + "<script>const x=document.getElementById('x');const t=()=>document.title='['+(x.value??x.innerText).replace(/\\u00a0/g,' ')+']';x.oninput=t;x.focus();setInterval(()=>x.focus(),300)</script>", System.Text.Encoding.UTF8);
            using var p = Process.Start(new ProcessStartInfo(edge, $"--user-data-dir=\"{dir}\\d\" --no-first-run --no-default-browser-check --disable-sync --app=\"file:///{page.Replace('\\', '/')}\"") { UseShellExecute = false })!;
            for (int i = 0; i < 100 && !Title().StartsWith("[]"); i++) await Task.Delay(200);
            Is(Title().StartsWith("[]"), $"browser {kind} is ready ({Title()})"); await Task.Delay(1000);
            var keys = new Keyboard(); var t = new Typist(keys);
            foreach (var s in new[] { "Send the report to John by Thursday", "Send the report to Jake by Friday, please.", "Hey, send the caf\u00e9 \ud83d\udc4d report to Jake by Friday, please. It is long enough to matter here.", "Send the caf\u00e9 \ud83d\udc4d report to Kate by Friday. It is long enough to matter here!" })
            {
                await Task.Run(() => t.Final(s)); for (int i = 0; i < 50 && !Title().StartsWith("[" + s + "]"); i++) await Task.Delay(50);
                Is(Title().StartsWith("[" + s + "]"), $"browser {kind}: {s}" + (Title().StartsWith("[" + s + "]") ? "" : "   got: " + Title()));
            }
            try { p.Kill(true); } catch (InvalidOperationException) { }
            await Task.Delay(500);
        }
    }
}
