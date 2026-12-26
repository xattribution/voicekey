using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
namespace Voicekey;

/// The small meter at the bottom of the screen while the microphone is on.
sealed class Overlay : Window
{
    [DllImport("user32")] static extern int GetWindowLongW(nint h, int i);
    [DllImport("user32")] static extern int SetWindowLongW(nint h, int i, int v);
    static readonly Brush Plate = Solid("#1C1C1E"), Live = Solid("#0A84FF"), Busy = Solid("#98989D");
    static Brush Solid(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    readonly Rectangle[] _bars = new Rectangle[9];
    readonly float[] _h = new float[9];
    readonly Engine _e; int _tick;

    public Overlay(Engine e)
    {
        _e = e; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ThemeMode = ThemeMode.None;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false; Width = 92; Height = 36; ResizeMode = ResizeMode.NoResize;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < _bars.Length; i++) row.Children.Add(_bars[i] = new Rectangle { Width = 4, Height = 4, RadiusX = 2, RadiusY = 2, Margin = new(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center });
        Content = new Border { Background = Plate, CornerRadius = new(18), Child = row };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000 | 0x20 | 0x80); };
        e.Talk.Changed += () => Dispatcher.BeginInvoke(Follow);
    }

    void Follow()
    {
        bool on = _e.Talk.Now is Dictation.Mode.Listening or Dictation.Mode.Finishing;
        if (on == IsVisible) return;
        if (!on) { Hide(); CompositionTarget.Rendering -= Draw; return; }
        Array.Clear(_h); var a = SystemParameters.WorkArea; Left = a.Left + (a.Width - Width) / 2; Top = a.Bottom - Height - 24;
        Show(); CompositionTarget.Rendering += Draw;
    }

    void Draw(object? s, EventArgs e)
    {
        bool live = _e.Talk.Now == Dictation.Mode.Listening; _tick++;
        if (live && _tick % 3 == 0) { Array.Copy(_h, 1, _h, 0, _h.Length - 1); _h[^1] = Math.Min(1, MathF.Sqrt(_e.Talk.Level) * 1.6f); }
        for (int i = 0; i < _bars.Length; i++)
        {
            double v = live ? _h[i] : 0.25 + 0.25 * Math.Sin(_tick / 9.0 - i * 0.7);
            _bars[i].Height = 4 + 18 * v; _bars[i].Fill = live ? Live : Busy;
        }
    }
}
