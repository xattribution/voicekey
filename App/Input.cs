using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace Voicekey;

/// Watches for the dictation key, and for anything else the user does while dictating.
sealed class Hooks
{
    public static readonly nint Mark = 0x564B4559; // tags our own keystrokes
    public Func<int> Key = () => 0;
    public Gesture Gesture { get; } = new();
    public event Action? Touched;               // another key or a click
    public Action<int>? Capture;                // set while choosing a new key

    delegate nint Proc(int code, nint w, nint l);
    [StructLayout(LayoutKind.Sequential)] struct KB { public int Vk, Scan, Flags, Time; public nint Extra; }
    [DllImport("user32")] static extern nint SetWindowsHookExW(int id, Proc p, nint mod, int thread);
    [DllImport("user32")] static extern nint CallNextHookEx(nint h, int code, nint w, nint l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? n);
    readonly Proc _key, _mouse;
    bool _down;

    public Hooks() { _key = OnKey; _mouse = OnMouse; }
    public void Start()
    {
        // Their own thread, so a busy window can never slow the whole keyboard down.
        var t = new Thread(() => { var m = GetModuleHandleW(null); SetWindowsHookExW(13, _key, m, 0); SetWindowsHookExW(14, _mouse, m, 0); Dispatcher.Run(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    static bool Passive(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0x14 or (>= 0xA0 and <= 0xA5) or (>= 0xAD and <= 0xB3); // modifiers and media keys

    nint OnKey(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KB>(l); bool down = w is 0x100 or 0x104;
            if (k.Extra != Mark)
            {
                if (Capture is { } c) { if (!down) { Capture = null; ThreadPool.QueueUserWorkItem(_ => c(k.Vk)); } return 1; }
                if (k.Vk == Key())
                {
                    if (down != _down) { if (down) Gesture.Down(); else Gesture.Up(); }
                    _down = down; return 1;
                }
                if (down && !Passive(k.Vk)) Touched?.Invoke();
            }
        }
        return CallNextHookEx(0, code, w, l);
    }
    nint OnMouse(int code, nint w, nint l)
    {
        if (code >= 0 && w is 0x201 or 0x204 or 0x207) Touched?.Invoke();
        return CallNextHookEx(0, code, w, l);
    }
}

/// Types into one window, and stops the moment that is no longer what the user expects.
sealed class Keyboard : IKeys
{
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public int Type, Gap; public ushort Vk, Scan; public int Flags, Time; public nint Extra; public long Pad; } // 40 bytes on x64
    [DllImport("user32")] static extern uint SendInput(int n, INPUT[] i, int size);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    public nint Window { get; } = GetForegroundWindow();
    volatile bool _off;
    public bool Off => _off;
    public string Lead = "";
    public void Release() => _off = true;

    static INPUT K(ushort vk, ushort scan, int flags) => new() { Type = 1, Vk = vk, Scan = scan, Flags = flags, Extra = Hooks.Mark };

    public bool Edit(int backspaces, string text)
    {
        // A held Ctrl would turn letters into shortcuts, so wait for it to come up.
        for (int i = 0; i < 100 && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(v => GetAsyncKeyState(v) < 0); i++) Thread.Sleep(10);
        if (Lead.Length > 0 && text.Length > 0) { text = Lead + text; Lead = ""; }
        var q = new List<INPUT>((backspaces + text.Length) * 2);
        for (int i = 0; i < backspaces; i++) { q.Add(K(8, 0x0E, 0)); q.Add(K(8, 0x0E, 2)); }
        foreach (var c in text) { q.Add(K(0, c, 4)); q.Add(K(0, c, 6)); }
        // Small batches, so a click or keypress half way through stops the rest.
        foreach (var part in q.Chunk(64))
        {
            if (_off || GetForegroundWindow() != Window) { _off = true; return false; }
            if (SendInput(part.Length, part, Marshal.SizeOf<INPUT>()) == 0) { _off = true; return false; }
            if (q.Count > 64) Thread.Sleep(1);
        }
        return true;
    }
}
