using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;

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
}

public partial class MainWindow : Window
{
    static readonly string[] PresetHex = { "#000000", "#FFFFFF", "#FF0000", "#FF8000", "#FFFF00", "#00FF00", "#00FFFF", "#0060FF", "#8000FF", "#FF40A0", "#FF00FF", "#808080" };
    readonly string _file;
    readonly Settings _s;
    readonly Dictionary<string, Rgb> _hero = new();
    Rgb _colour;
    bool _syncing;

    bool Flat => LookFlat.IsChecked == true;
    void Look_Checked(object s, RoutedEventArgs e) => RefreshLook();
    void RefreshLook()
    {
        if (LookText == null) return; // the window is still being made
        LookText.Text = Flat ? "One solid colour, no shadows and no glow." : "The game's light and shadows show on the colour.";
    }

    static bool _testRun; // started with its own --data folder, so it never touches the real game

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
        NavKovaaks.Visibility = _kovaaks != null ? Visibility.Visible : Visibility.Collapsed;
        foreach (var h in PresetHex)
        {
            var b = new Button { Width = 34, Height = 34, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0), Background = Brush(h), ToolTip = h };
            System.Windows.Automation.AutomationProperties.SetName(b, "Colour " + h);
            b.Click += (_, _) => { Rgb.TryParse(h, out var c); SetColour(c); };
            Presets.Children.Add(b);
        }
        Load(_s.Current);
        RefreshSets();
        NavHome.IsChecked = true;
        Say("Pick a page on the left.");
        Watch();
        RefreshSoundCap();
        SetUpTrainer(trainer);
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

    static SolidColorBrush Brush(string hex) { Rgb.TryParse(hex, out var c); return new SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B)); }
    void Say(string t) => Status.Text = t;
    static string Plural(int n, string w) => n == 1 ? $"1 {w}" : $"{n:N0} {w}s";

    void Load(ColourSet set)
    {
        _hero.Clear();
        foreach (var (k, v) in set.Heroes) if (Heroes.All.Contains(k) && Rgb.TryParse(v, out var c)) _hero[k] = c;
        (set.Glow > 0 ? LookFlat : LookNormal).IsChecked = true;
        SetColour(Rgb.TryParse(set.Colour, out var m) ? m : new Rgb(0, 255, 0));
        RefreshHeroes();
    }

    ColourSet Snapshot(string name) => new() { Name = name, Colour = _colour.Hex, Glow = Flat ? 1 : 0, Heroes = _hero.ToDictionary(x => x.Key, x => x.Value.Hex) };

    void Save()
    {
        _s.Current = Snapshot("");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Couldn't save your settings: " + ex.Message); }
    }

    void SetColour(Rgb c, bool fromBox = false)
    {
        _colour = c;
        Swatch.Background = Logo.Background = Brush(c.Hex);
        if (!fromBox) { _syncing = true; HexBox.Text = c.Hex; _syncing = false; }
        HexBox.ClearValue(BorderBrushProperty);
        ApplyButton.IsEnabled = true; RefreshLook();
        if (HeroList.Items.Count > 0) RefreshHeroes();
    }

    void RefreshHeroes()
    {
        var sel = HeroList.SelectedItems.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToHashSet();
        var top = HeroList.Items.Count > 0 ? Find<ScrollViewer>(HeroList)?.VerticalOffset ?? 0 : 0;
        HeroList.Items.Clear();
        foreach (var h in Heroes.All)
        {
            bool own = _hero.TryGetValue(h, out var c);
            var row = new DockPanel();
            var sw = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = (System.Windows.Media.Brush)FindResource("Line"), Background = Brush((own ? c : _colour).Hex), Margin = new Thickness(0, 0, 10, 0) };
            var tag = new TextBlock { Text = own ? c.Hex : "Main colour", Foreground = (System.Windows.Media.Brush)FindResource(own ? "Accent" : "Dim") };
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag); row.Children.Add(sw); row.Children.Add(new TextBlock { Text = h });
            var item = new ListBoxItem { Content = row, Tag = h, IsSelected = sel.Contains(h) };
            System.Windows.Automation.AutomationProperties.SetName(item, $"{h}, {tag.Text}");
            HeroList.Items.Add(item);
        }
        Find<ScrollViewer>(HeroList)?.ScrollToVerticalOffset(top);
        HeroResetButton.IsEnabled = _hero.Count > 0;
        HeroCount.Text = _hero.Count == 0 ? "All use the main colour" : $"{_hero.Count} with their own";
    }

    static T? Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if ((c as T ?? Find<T>(c)) is T t) return t;
        }
        return null;
    }

    void RefreshSets()
    {
        Sets.Items.Clear();
        foreach (var s in _s.Sets)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Background = Brush(s.Colour), Margin = new Thickness(0, 0, 10, 0) });
            row.Children.Add(new TextBlock { Text = s.Name + (s.Heroes.Count > 0 ? $"  (+{s.Heroes.Count})" : "") });
            Sets.Items.Add(new ListBoxItem { Content = row, Tag = s });
        }
    }

    void RefreshHome()
    {
        bool ok = _s.Addons != null && Directory.Exists(_s.Addons);
        FolderBox.Text = _s.Addons ?? "Not found yet";
        SideStatus.Text = ok ? "Addons folder found" : "Addons folder not found";
        var ours = ok ? Painter.FindOurs(_s.Addons!) : null;
        InstalledSwatch.Background = ours != null && ours.Colour != "" ? Brush(ours.Colour) : System.Windows.Media.Brushes.Transparent;
        InstalledText.Text = ours != null ? $"Main colour {ours.Colour}{(ours.Glow ? ", glowing" : ours.Flat ? ", KovaaK's look" : "")}\nInstalled as {Path.GetFileName(ours.File)}" : "Heroes have their normal colours";
        var fps = Fps();
        HomeMore.Text = $"Stretched view: {(Size(_s.Stretch) is var (w, h) ? $"{w} × {h}" : "off")}\nHit sounds from KovaaK's: {(ok && Painter.FindOurs(_s.Addons!, Painter.SoundMarker) != null ? "on" : "off")}\nFPS settings: {(fps.Found ? $"{fps.On().Count + (SoundCap.Installed(_s.Addons) ? 1 : 0)} of {FpsSettings.All.Length} on" : "not found yet")}";
        RemoveButton.IsEnabled = NormalButton.IsEnabled = ours != null;
        bool off = ok && Painter.ModsEnabled(_s.Addons!) == false;
        ModsWarning.Visibility = off ? Visibility.Visible : Visibility.Collapsed;
        ModsWarning.Text = "Deadlock isn't set up to load mods right now. Start it with your mod manager's modded launch.";
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        PageHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageColour.Visibility = NavColour.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageKovaaks.Visibility = NavKovaaks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ApplyButton.Visibility = NavColour.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NormalButton.Visibility = ApplyButton.Visibility;
        PageFps.Visibility = NavFps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavFps.IsChecked == true) ReadFps();
        PageView.Visibility = NavView.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavView.IsChecked == true) ReadView();
        if (NavKovaaks.IsChecked == true) ReadKovaaks();
        PageFolder.Visibility = NavFolder.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RefreshHome();
    }

    void GoColour_Click(object s, RoutedEventArgs e) => NavColour.IsChecked = true;

    static bool AskColour(Rgb start, out Rgb c)
    {
        using var d = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(start.R, start.G, start.B) };
        bool ok = d.ShowDialog() == System.Windows.Forms.DialogResult.OK;
        c = new Rgb(d.Color.R, d.Color.G, d.Color.B);
        return ok;
    }

    void Pick_Click(object s, RoutedEventArgs e) { if (AskColour(_colour, out var c)) SetColour(c); }
    void Random_Click(object s, RoutedEventArgs e) { var b = new byte[3]; Random.Shared.NextBytes(b); SetColour(new Rgb(b[0], b[1], b[2])); }

    void Hex_Changed(object s, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (Rgb.TryParse(HexBox.Text, out var c)) SetColour(c, true);
        else { HexBox.BorderBrush = System.Windows.Media.Brushes.IndianRed; ApplyButton.IsEnabled = false; }
    }

    List<string> Selected() => HeroList.SelectedItems.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToList();

    void HeroPick_Click(object s, RoutedEventArgs e)
    {
        var sel = Selected();
        if (sel.Count == 0) { Say("Select a hero first."); return; }
        if (!AskColour(_hero.TryGetValue(sel[0], out var cur) ? cur : _colour, out var c)) return;
        foreach (var h in sel) _hero[h] = c;
        RefreshHeroes();
    }
    void HeroClear_Click(object s, RoutedEventArgs e) { foreach (var h in Selected()) _hero.Remove(h); RefreshHeroes(); }
    void HeroReset_Click(object s, RoutedEventArgs e) { _hero.Clear(); RefreshHeroes(); }

    void SaveSet_Click(object s, RoutedEventArgs e)
    {
        var name = SetName.Text.Trim();
        if (name == "") { Say("Type a name for the set first."); return; }
        int i = _s.Sets.FindIndex(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) _s.Sets[i] = Snapshot(name); else _s.Sets.Add(Snapshot(name));
        SetName.Clear(); RefreshSets(); Save();
        Say(i >= 0 ? $"Updated \"{name}\"." : $"Saved \"{name}\".");
    }
    void UseSet_Click(object s, RoutedEventArgs e) { if (Sets.SelectedItem is ListBoxItem { Tag: ColourSet x }) { Load(x); Say($"Loaded \"{x.Name}\". Press Apply to game to use it."); } }
    void DeleteSet_Click(object s, RoutedEventArgs e) { if (Sets.SelectedItem is ListBoxItem { Tag: ColourSet x }) { _s.Sets.Remove(x); RefreshSets(); Save(); Say($"Deleted \"{x.Name}\"."); } }

    void Browse_Click(object s, RoutedEventArgs e)
    {
        using var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose Deadlock's addons folder (game\\citadel\\addons)", UseDescriptionForTitle = true, SelectedPath = _s.Addons ?? "" };
        if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        _s.Addons = d.SelectedPath; Save(); RefreshHome();
        Say(File.Exists(Path.Combine(d.SelectedPath, "..", "gameinfo.gi")) ? "Folder saved." : "Folder saved, but it doesn't look like Deadlock's addons folder.");
    }
    void Detect_Click(object s, RoutedEventArgs e)
    {
        if (Painter.DetectAddons() is string a) { _s.Addons = a; Save(); Say("Found Deadlock."); } else Say("Couldn't find Deadlock. Use Browse to choose the folder.");
        RefreshHome();
    }
    void OpenFolder_Click(object s, RoutedEventArgs e) { if (Directory.Exists(_s.Addons)) Process.Start(new ProcessStartInfo(_s.Addons!) { UseShellExecute = true }); }

    static bool GameRunning() => !_testRun && Process.GetProcessesByName("deadlock").Length > 0;

    async void Apply_Click(object s, RoutedEventArgs e)
    {
        if (_s.Addons == null || !Directory.Exists(Path.GetDirectoryName(_s.Addons))) { NavFolder.IsChecked = true; Say("Choose Deadlock's addons folder first."); return; }
        var fps = Fps(); bool flat = Flat, bloom = fps.Found && Glowing(); // colours from 2.4 may have turned bloom on: put it back
        if (bloom && GameRunning()) { Say("Close Deadlock first. This turns the old glow off in the video settings, and the game saves its own when it closes."); return; }
        ApplyButton.IsEnabled = false; Say("Painting…");
        var (dir, colour, per) = (_s.Addons, _colour, new Dictionary<string, Rgb>(_hero));
        try
        {
            Directory.CreateDirectory(dir);
            var r = await Task.Run(() => Painter.Apply(dir, colour, per, flat));
            if (bloom) fps.SetGlow(false);
            Save();
            Say($"Applied {colour.Hex}{(per.Count > 0 ? $" and {Plural(per.Count, "hero colour")}" : "")}{(flat ? " with the KovaaK's look" : "")}: wrote {Path.GetFileName(r.File)}. " +
                (GameRunning() ? "Restart Deadlock to see it." : "Start Deadlock to see it.") +
                (r.Overrides.Count > 0 ? $" Note: {string.Join(", ", r.Overrides)} loads first and changes some of the same files, so those parts keep that mod's look." : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Say(GameRunning() ? "Deadlock is using the old pack. Close the game and apply again." : "Couldn't write the pack: " + ex.Message);
        }
        finally { ApplyButton.IsEnabled = true; RefreshHome(); }
    }

    void Remove_Click(object s, RoutedEventArgs e)
    {
        if (_s.Addons == null || Painter.FindOurs(_s.Addons) is not { } p) return;
        if (p.Glow && GameRunning()) { Say("Close Deadlock first, then remove the colours."); return; }
        if (MessageBox.Show(this, $"Remove {Path.GetFileName(p.File)}? Heroes go back to normal. Your colours stay saved here.", "LockTune", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        RemoveColours(p);
    }
    void RemoveColours(PackInfo p)
    {
        try { File.Delete(p.File); if (p.Glow && Fps() is { Found: true } f) f.SetGlow(false); Say("Removed. Heroes are back to normal the next time Deadlock starts."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(GameRunning() ? "Deadlock is using the pack. Close the game and try again." : "Couldn't remove it: " + ex.Message); }
        RefreshHome();
    }

    protected override void OnClosed(EventArgs e) { Unswitch(); Save(); base.OnClosed(e); }
}
