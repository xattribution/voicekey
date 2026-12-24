using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace Voicekey;

sealed class SettingsWindow : Window
{
    readonly Engine _e; readonly StackPanel _page = new() { Margin = new(24, 16, 24, 24) };
    readonly ContentControl _status = new(); CancellationTokenSource? _fetching; string _problem = ""; double _done; bool _cleanReady, _noOllama;

    public SettingsWindow(Engine e)
    {
        _e = e; Title = "Settings"; Width = 480; SizeToContent = SizeToContent.Height; MaxHeight = 860; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/voicekey.ico"));
        Content = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        var key = new Button { Content = KeyName(e.Set.Key), MinWidth = 180 };
        key.Click += (_, _) => { key.Content = "Press a key"; e.Hooks.Capture = vk => Dispatcher.Invoke(() => { if (vk is not (0x1B or 0x01)) { e.Set.Key = vk; e.Set.Save(); } key.Content = KeyName(e.Set.Key); }); };
        Closed += (_, _) => { e.Hooks.Capture = null; e.Changed -= Later; _fetching?.Cancel(); };

        var mic = new ComboBox { Width = 260, DisplayMemberPath = "Name" };
        var all = new List<Choice> { new("", "Windows default") }; all.AddRange(Mic.All().Select(m => new Choice(m.Id, m.Name)));
        mic.ItemsSource = all; mic.SelectedItem = all.FirstOrDefault(c => c.Id == e.Set.Mic) ?? all[0];
        mic.SelectionChanged += (_, _) => { e.Set.Mic = ((Choice)mic.SelectedItem).Id; e.Set.Save(); };

        var clean = new CheckBox { IsChecked = e.Set.CleanUp }; clean.Click += (_, _) => { e.Set.CleanUp = clean.IsChecked == true; e.Set.Save(); _ = Look(); };
        var login = new CheckBox { IsChecked = Settings.AtLogin };
        login.Click += (_, _) => { try { Settings.AtLogin = login.IsChecked == true; } catch (System.IO.IOException x) { login.IsChecked = false; _problem = x.Message; Draw(); } };

        var words = new TextBox { Text = string.Join(Environment.NewLine, e.Set.Words), AcceptsReturn = true, Height = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
        words.TextChanged += (_, _) => { e.Set.Words = [.. words.Text.Split(['\r', '\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct()]; e.Set.Save(); };

        _page.Children.Add(_status);
        _page.Children.Add(Row("Dictation key", "Press it once to start and again to stop. Any other key or a click ends it early.", key));
        _page.Children.Add(Row("Microphone", null, mic));
        _page.Children.Add(Row("Clean up when I stop", "Removes fillers and false starts and fixes punctuation. Runs on this PC through Ollama.", clean));
        _page.Children.Add(Row("Start with Windows", null, login));
        var label = Row("My words", "Names and terms to listen for, one per line. Spell them the way you want them typed.", null); label.Margin = new(0, 12, 0, 8);
        _page.Children.Add(label); _page.Children.Add(words);
        e.Changed += Later; Draw(); _ = Look();
    }

    sealed record Choice(string Id, string Name);
    void Later() => Dispatcher.BeginInvoke(Draw);

    static Grid Row(string name, string? help, FrameworkElement? control)
    {
        var g = new Grid { MinHeight = 48 }; g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = name, FontSize = 15 });
        if (help is not null) left.Children.Add(new TextBlock { Text = "\uE946", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Margin = new(8, 3, 0, 0), Opacity = 0.7, ToolTip = new ToolTip { Content = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 } }, Focusable = true });
        g.Children.Add(left);
        if (control is not null) { control.VerticalAlignment = VerticalAlignment.Center; System.Windows.Automation.AutomationProperties.SetName(control, name); Grid.SetColumn(control, 1); g.Children.Add(control); }
        return g;
    }

    async Task Look() { var s = await _e.Cleaner.Check(); _cleanReady = s == Cleaner.State.Ready; _noOllama = s == Cleaner.State.NoOllama; Draw(); }

    long Missing => new[] { Engine.Fast, Engine.Careful }.Where(m => !m.Here).Sum(m => m.Size);

    void Draw()
    {
        _status.Content = null; _status.Margin = new(0, 0, 0, 8);
        bool speech = Missing > 0, clean = _e.Set.CleanUp && !_cleanReady && !_noOllama;
        if (_fetching is not null)
        {
            var p = new StackPanel(); p.Children.Add(new TextBlock { Text = $"Downloading {_done:P0}", FontSize = 15, Margin = new(0, 0, 0, 8) }); p.Children.Add(new ProgressBar { Value = _done, Maximum = 1, Height = 6 }); _status.Content = p; return;
        }
        if (_problem != "" || _e.Note != "") { _status.Content = Ask(_problem != "" ? _problem : _e.Note, "Try again", () => { _problem = ""; if (speech || clean) _ = Fetch(); else _ = _e.Start(); }); return; }
        if (speech || clean) { _status.Content = Ask(speech ? $"Speech models needed, {(Missing + (clean ? CLEAN_SIZE : 0)) / 1e9:0.0} GB" : $"Cleanup model needed, {CLEAN_SIZE / 1e9:0.0} GB", "Download", () => _ = Fetch()); return; }
        if (_e.Set.CleanUp && _noOllama) { _status.Content = Ask("Cleanup needs Ollama", "Get Ollama", () => Process.Start(new ProcessStartInfo("https://ollama.com/download") { UseShellExecute = true })); return; }
        if (_e.Now == Engine.Mode.Loading) _status.Content = Ask("Loading speech models", null, null);
    }

    static Grid Ask(string text, string? action, Action? go)
    {
        var g = new Grid { MinHeight = 48 }; g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        if (action is not null) { var b = new Button { Content = action, MinWidth = 120, Margin = new(16, 0, 0, 0) }; b.SetResourceReference(StyleProperty, "AccentButtonStyle"); b.Click += (_, _) => go!(); Grid.SetColumn(b, 1); g.Children.Add(b); }
        return g;
    }

    async Task Fetch()
    {
        _fetching = new(); _done = 0; Draw(); var stop = _fetching.Token;
        try
        {
            var files = new[] { Engine.Fast, Engine.Careful }.Where(m => !m.Here).ToArray(); bool clean = _e.Set.CleanUp && !_cleanReady && !_noOllama;
            double total = files.Sum(f => f.Size) + (clean ? CLEAN_SIZE : 0), before = 0; var last = Stopwatch.StartNew();
            void At(double bytes) { _done = bytes / total; if (last.ElapsedMilliseconds > 200) { last.Restart(); Later(); } }
            foreach (var f in files) { await f.Fetch(n => At(before + n), stop); before += f.Size; }
            if (clean) { await _e.Cleaner.Pull(p => At(before + p * CLEAN_SIZE), stop); _cleanReady = true; }
            _problem = "";
        }
        catch (OperationCanceledException) { }
        catch (Exception x) { Settings.Log(x.ToString()); _problem = x.Message; }
        finally { _fetching = null; }
        Draw(); if (_e.Now == Engine.Mode.Setup) await _e.Start();
    }

    const long CLEAN_SIZE = 6583656264;

    static string KeyName(int vk) => vk switch { 0xA3 => "Right Ctrl", 0xA2 => "Left Ctrl", 0xA5 => "Right Alt", 0xA4 => "Left Alt", 0xA1 => "Right Shift", 0xA0 => "Left Shift", 0x5C => "Right Windows", 0x14 => "Caps Lock", 0x91 => "Scroll Lock", 0x13 => "Pause", _ => new KeyConverter().ConvertToString(KeyInterop.KeyFromVirtualKey(vk)) ?? $"Key {vk}" };
}
