using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using RadioButton = System.Windows.Controls.RadioButton;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace HeroPainter;

public sealed class ColourSet
{
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "#00FF00";
    public Dictionary<string, string> Heroes { get; set; } = new();
    public int Glow { get; set; } // 0 = normal look, 1 = KovaaK's look (2.4 saved its glow strength here)
}

public sealed class Settings
{
    public string? Addons { get; set; }
    public string? Stretch { get; set; } // "1440x1080", "" = off, null = never set
    public bool KeepHud { get; set; } = true;
    public ColourSet Current { get; set; } = new();
    public List<ColourSet> Sets { get; set; } = new();
    public double[]? Window { get; set; } // left, top, width, height, 1 = maximised
}

/// <summary>The window around the pages: the menu, the message, and the bar that says whether a page is in the game. Every page has its own file.</summary>
public partial class MainWindow : Window
{
    readonly string _file;
    readonly Settings _s;
    bool _syncing; // the app is filling in a page, nobody is choosing anything
    static bool _testRun; // started with its own --data folder, so it never touches the real game

    /// <summary>What a page shows at the bottom. Blocked: why nothing can be applied right now. Nothing: nothing is chosen that would change the game.</summary>
    sealed record State(Lamp Lamp, string Now, bool CanUndo, string? Blocked = null, bool Nothing = false);
    sealed record Page(RadioButton Nav, FrameworkElement Body, string Title, string Lead, Button? Row = null, Func<State>? State = null, Action? Read = null, Action? Apply = null, Action? Undo = null, string UndoTip = "", bool NeedsClosed = true);
    readonly Page[] _pages;
    Page _page;

    public MainWindow(string? dataDir_, string? addons, string? user = null, string? kovaaks = null, string? trainer = null)
    {
        InitializeComponent();
        var dataDir = dataDir_ ?? DataFolder();
        _file = Path.Combine(dataDir, "settings.json");
        try { _s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file)) ?? new(); } catch { _s = new(); }
        if (addons != null) _s.Addons = addons;
        else if (_s.Addons == null || !Directory.Exists(_s.Addons)) _s.Addons = Painter.DetectAddons();
        _testRun = dataDir_ != null;
        (_data, _user, _kovaaks) = (dataDir, user ?? DeadlockSettings.DetectUser(), kovaaks ?? Kovaaks.Detect());
        _pages = new Page[]
        {
            new(NavHome, PageHome, "Your Deadlock", "What LockTune has set up in your game right now.", Read: ReadHome),
            new(NavColour, PageColour, "Hero colours", "Pick one colour for everybody, or click a hero to give them their own. Ctrl+click picks several.", GoColour, ColourState, ReadColours, ApplyColours, UndoColours, "Takes the colours out of the game. Your colours stay saved here.", false),
            new(NavView, PageView, "Stretched view", "Makes heroes look wider, so they're easier to hit.", GoView, ViewState, ReadView, ApplyView, UndoView, "Puts back the view and window settings you had before LockTune"),
            new(NavFps, PageFps, "Max FPS", "Makes Deadlock lighter to run. In our test: 282 to 339 FPS with a Ryzen 5 7600X and an RTX 4070 SUPER. Yours will be different.", GoFps, FpsState, ReadFps, ApplyFps, UndoFps, "Puts back the settings you had before LockTune"),
            new(NavKovaaks, PageKovaaks, "KovaaK's import", "Aim in Deadlock with the same settings you train with.", GoKovaaks, KovaaksState, ReadKovaaks, ApplyKovaaks, UndoKovaaks, "Puts back your old sensitivity and crosshair, and removes the hit sounds"),
            new(NavSettings, PageSettings, "Settings", "Where Deadlock is, and how to undo everything.", Read: ReadSettings),
        };
        _page = _pages[0];
        NavKovaaks.Visibility = GoKovaaks.Visibility = _kovaaks != null ? Visibility.Visible : Visibility.Collapsed;
        SetUpColours(); SetUpTrainer(trainer);
        _open = GameRunning(); ReadAll(); NavHome.IsChecked = true;
        RestoreWindow(); RefreshSoundCap(); Watch();
        _pulse.Tick += (_, _) => Beat(); _pulse.Start(); Beat();
    }

    static MainWindow() => EventManager.RegisterClassHandler(typeof(ScrollViewer), MouseWheelEvent, new MouseWheelEventHandler(Wheel));
    /// <summary>When the list under the mouse can't scroll any further, the wheel scrolls the page around it.</summary>
    static void Wheel(object s, MouseWheelEventArgs e)
    {
        var v = (ScrollViewer)s;
        if (e.Handled || (e.Delta < 0 ? v.VerticalOffset < v.ScrollableHeight : v.VerticalOffset > 0) || System.Windows.Media.VisualTreeHelper.GetParent(v) is not UIElement around) return;
        e.Handled = true; around.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    /// <summary>The app was called Hero Painter before 2.0: its colours, choices and undo logs are taken over once.</summary>
    static string DataFolder()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Migrate(Path.Combine(root, "HeroPainter"), Path.Combine(root, "LockTune"));
    }
    internal static string Migrate(string old, string now)
    {
        if (Directory.Exists(now) || !Directory.Exists(old)) return now;
        try
        {
            var tmp = Directory.CreateDirectory(now + ".new").FullName;
            foreach (var f in Directory.GetFiles(old)) File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)), true);
            Directory.Move(tmp, now); return now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return old; } // keep using the old folder rather than lose the undo logs
    }

    void Save()
    {
        _s.Current = Snapshot("");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(Tone.Bad, "Couldn't save your settings: " + ex.Message); }
    }

    static bool Known(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or JsonException; // a file or folder problem that can be explained
    static SolidColorBrush Paint(Rgb c) { var b = new SolidColorBrush(Wpf(c)); b.Freeze(); return b; }
    static System.Windows.Media.Color Wpf(Rgb c) => System.Windows.Media.Color.FromRgb(c.R, c.G, c.B);
    Brush Res(string name) => (Brush)FindResource(name);
    static string Plural(int n, string w) => n == 1 ? $"1 {w}" : $"{n:N0} {w}s";
    bool Found => _s.Addons != null && Directory.Exists(Path.GetDirectoryName(_s.Addons)); // Deadlock's folder; addons itself is made when it's needed
    string? AddonsNow => Directory.Exists(_s.Addons) ? _s.Addons : null;

    // ---- Pages, lamps and the bar

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_pages == null || _pages.FirstOrDefault(p => p.Nav == sender) is not { } page) return;
        _page = page;
        foreach (var p in _pages) p.Body.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        (PageTitle.Text, PageLead.Text) = (page.Title, page.Lead);
        ReadAgain.Visibility = page.Nav == NavKovaaks ? Visibility.Visible : Visibility.Collapsed;
        Bar.Visibility = page.State != null ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.ToolTip = page.UndoTip;
        ReadAll(page);
        if (IsLoaded && Ui.Fast.TimeSpan > TimeSpan.Zero) page.Body.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, Ui.Fast));
    }
    void Go_Click(object s, RoutedEventArgs e) => _pages.First(p => p.Row == s).Nav.IsChecked = true;
    void GoSettings_Click(object s, RoutedEventArgs e) => NavSettings.IsChecked = true;

    /// <summary>Reads what is in the game now. Choices that aren't applied yet stay as they are.</summary>
    void ReadAll(Page? only = null)
    {
        if (_busy == null) // files that are being written right now are read when that's done
            try
            {
                _modsOn = Found ? Painter.ModsEnabled(_s.Addons!) : null;
                foreach (var p in _pages.Where(p => only != null ? p == only : p.State != null && p.Nav.Visibility == Visibility.Visible)) p.Read!();
                if (_kovaaks == null) ReadImport(); // the drawings show Deadlock's crosshair either way
                if (only == null && _page.State == null) _page.Read!();
                _readSorry = null;
            }
            catch (Exception ex) when (Known(ex)) { if (_readSorry != ex.Message) Say(Tone.Bad, "Couldn't read Deadlock's files: " + ex.Message); _readSorry = ex.Message; }
        RefreshBar();
    }
    bool? _modsOn;      // Deadlock is set up to load mods; null when that can't be seen
    string? _readSorry; // said once, not every time the window comes to the front

    /// <summary>Shows for every page whether it's in the game, and for this page what its buttons would do.</summary>
    void RefreshBar()
    {
        foreach (var p in _pages.Where(p => p.State != null))
        {
            var s = p.State!(); Ui.SetLamp(p.Nav, s.Lamp); Ui.SetLamp(p.Row!, s.Lamp); Ui.SetMore(p.Row!, s.Now);
            System.Windows.Automation.AutomationProperties.SetHelpText(p.Nav, Words(s.Lamp));
            if (p != _page) continue;
            var why = !Found ? "Choose Deadlock's folder first." : s.Blocked ?? (_open && p.NeedsClosed ? "Close Deadlock to change this. It saves its own settings when it closes." : null);
            Ui.SetLamp(BarLamp, s.Lamp); BarText.Text = Words(s.Lamp);
            BarMore.Text = why ?? (s.Lamp == Lamp.Changed ? "In your game now: " + char.ToLowerInvariant(s.Now[0]) + s.Now[1..] : s.Now); BarMore.Foreground = Res(why != null ? "Accent" : "Dim");
            ApplyButton.Content = !Found ? "Choose folder" : _busy ?? "Apply to game";
            ApplyButton.IsEnabled = !Found || why == null && s.Lamp != Lamp.On && !s.Nothing && _busy == null;
            UndoButton.IsEnabled = Found && s.CanUndo && _busy == null && !(_open && p.NeedsClosed);
        }
        RefreshHome();
    }
    static string Words(Lamp l) => l switch { Lamp.On => "In your game", Lamp.Changed => "Not applied yet", _ => "Not in your game" };

    string? _busy; // what the Apply button says while it works
    void Apply_Click(object s, RoutedEventArgs e) { if (Found) Try(_page.Apply!, "Couldn't change the game: "); else NavSettings.IsChecked = true; }
    void Undo_Click(object s, RoutedEventArgs e) => Try(_page.Undo!, "Couldn't undo: ");
    void Try(Action a, string sorry)
    {
        if (_page.NeedsClosed && GameRunning()) { Say(Tone.Warn, "Close Deadlock first. It saves its own settings when it closes."); return; }
        try { a(); } catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, sorry + ex.Message); }
        ReadAll();
    }

    // ---- Messages

    enum Tone { Good, Info, Warn, Bad }
    Action? _noteAction;
    readonly DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(9) };

    /// <summary>One message above the bar. Good news goes away by itself, a problem stays until it's read.</summary>
    void Say(Tone tone, string text, string? button = null, Action? action = null)
    {
        (NoteIcon.Text, NoteIcon.Foreground) = tone switch { Tone.Good => ("\uE73E", Res("On")), Tone.Info => ("\uE946", Res("Dim")), Tone.Warn => ("\uE7BA", Res("Accent")), _ => ("\uEA39", Res("Bad")) };
        NoteText.Text = text; NoteButton.Content = button; _noteAction = action; NoteButton.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
        Note.Visibility = Visibility.Visible;
        if (IsLoaded && Ui.Fast.TimeSpan > TimeSpan.Zero) Note.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Fast));
        _noteTimer.Stop(); _noteTimer.Tick -= NoteDone; _noteTimer.Tick += NoteDone;
        if (tone is Tone.Good or Tone.Info) _noteTimer.Start();
        UIElementAutomationPeer.CreatePeerForElement(NoteText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
    void NoteDone(object? s, EventArgs e) { if (!Note.IsMouseOver && !Note.IsKeyboardFocusWithin) Quiet(); } // not while somebody is about to press its button
    void Quiet() { _noteTimer.Stop(); Note.Visibility = Visibility.Collapsed; _noteAction = null; }
    void NoteClose_Click(object s, RoutedEventArgs e) => Quiet();
    void NoteButton_Click(object s, RoutedEventArgs e) { var a = _noteAction; Quiet(); a?.Invoke(); }

    // ---- Deadlock itself

    readonly DispatcherTimer _pulse = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _open; // Deadlock is running
    static bool GameRunning()
    {
        var all = Process.GetProcessesByName(TrainerGame); foreach (var p in all) p.Dispose();
        return all.Length > 0;
    }

    void Beat()
    {
        bool open = GameRunning();
        if (open != _open) { _open = open; if (!open) ReadAll(); else RefreshBar(); } // Deadlock saves its settings when it closes
        Tick(open); if (_trainer != null) RefreshTrainer(open);
        Ui.SetLamp(GameLamp, open ? Lamp.On : Lamp.Off);
        if (GameText.Text != (open ? "Deadlock is open" : "Deadlock is closed")) GameText.Text = open ? "Deadlock is open" : "Deadlock is closed";
        StartGame.IsEnabled = !open && Found && _trainerStart == null;
    }

    void StartGame_Click(object s, RoutedEventArgs e)
    {
        if (_testRun) { Say(Tone.Info, "This is a test run, so Deadlock isn't started."); return; }
        try
        {
            Process.Start(new ProcessStartInfo("steam://rungameid/1422450") { UseShellExecute = true });
            Say(Tone.Info, "Steam is starting Deadlock." + (Size(_s.Stretch) != null ? " Keep LockTune open while you play." : ""));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say(Tone.Bad, "Couldn't start Steam: " + ex.Message); }
    }

    // ---- The window

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; int dark = 1, side = 0x16120F; // the menu's colour, as blue green red
        DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref side, 4); // older Windows ignores what it doesn't know
    }

    void RestoreWindow()
    {
        if (_s.Window is not { Length: 5 } w || w.Any(x => !double.IsFinite(x))) return;
        (Width, Height) = (Math.Max(MinWidth, w[2]), Math.Max(MinHeight, w[3]));
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (screen.Contains(new Rect(w[0] + 40, w[1], 200, 40))) { WindowStartupLocation = WindowStartupLocation.Manual; (Left, Top) = (w[0], w[1]); } // its title bar can still be reached
        if (w[4] == 1) WindowState = WindowState.Maximized;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { NavColour.IsChecked = true; SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (IsLoaded) ReadAll(); } // something else may have changed the files

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e); // a closed window doesn't know its place anymore
        if (RestoreBounds is { IsEmpty: false } b) _s.Window = new[] { b.Left, b.Top, b.Width, b.Height, WindowState == WindowState.Maximized ? 1 : 0 };
    }
    protected override void OnClosed(EventArgs e) { _pulse.Stop(); Unswitch(); Save(); base.OnClosed(e); }
}
