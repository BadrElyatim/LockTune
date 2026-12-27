using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;
using RadioButton = System.Windows.Controls.RadioButton;

namespace HeroPainter;

/// <summary>One hero in the list: a face on a plate in the colour they will have.</summary>
public sealed class HeroTile : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string Short => Name == Heroes.Other ? "···" : string.Concat(Name.Replace("The ", "").Split(' ').Where(w => char.IsLetter(w[0])).Take(2).Select(w => w[0]));
    public ImageSource? Face { get; set; }
    public Brush? Plate { get; private set; }
    public Brush? Ink { get; private set; } // for the initials
    public string Tip { get; private set; } = "";
    public Visibility OwnShown { get; private set; } = Visibility.Collapsed;
    public Visibility Shown { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Changed(string what) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(what));

    Rgb? _colour;
    /// <summary>Only tells the list about what really changes, because this runs for every hero while the colour ring is dragged.</summary>
    public void Wear(Rgb c, bool own, Brush plate)
    {
        if (_colour != c) { _colour = c; Plate = plate; Changed(nameof(Plate)); }
        var ink = Face != null ? Brushes.Transparent : c.R * .3 + c.G * .59 + c.B * .11 > 130 ? Brushes.Black : Brushes.White; if (Ink != ink) { Ink = ink; Changed(nameof(Ink)); }
        var shown = own ? Visibility.Visible : Visibility.Collapsed; if (OwnShown != shown) { OwnShown = shown; Changed(nameof(OwnShown)); }
        var tip = $"{Name}: {(own ? MainWindow.NameOf(c) : "main colour")}"; if (Tip != tip) { Tip = tip; Changed(nameof(Tip)); }
    }
}

public partial class MainWindow
{
    static readonly (string Name, string Hex)[] PresetColours = { ("Black", "#000000"), ("White", "#FFFFFF"), ("Grey", "#808080"), ("Red", "#FF0000"), ("Orange", "#FF8000"), ("Yellow", "#FFFF00"),
        ("Green", "#00FF00"), ("Cyan", "#00FFFF"), ("Blue", "#0060FF"), ("Purple", "#8000FF"), ("Pink", "#FF40A0"), ("Magenta", "#FF00FF") };
    internal static string NameOf(Rgb c) => PresetColours.FirstOrDefault(p => p.Hex == c.Hex).Name?.ToLowerInvariant() ?? c.Hex;

    readonly Dictionary<string, Rgb> _hero = new(); // heroes with their own colour
    Rgb _colour;                                    // everybody else
    double _hue = 120, _sat = 1, _val = 1;          // the picker; black and grey don't remember a hue by themselves
    HeroTile[] _tiles = Array.Empty<HeroTile>();
    PackInfo? _pack;    // the colours in the game now
    bool _coloursTouched; // changed here since the last apply
    bool _facesTried;
    bool Flat => LookFlat.IsChecked == true;
    List<HeroTile> Picked => HeroList.SelectedItems.Cast<HeroTile>().ToList();

    void SetUpColours()
    {
        foreach (var (name, hex) in PresetColours)
        {
            Rgb.TryParse(hex, out var c);
            var b = new RadioButton { Style = (Style)FindResource("Dot"), Background = Paint(c), Tag = c, ToolTip = name, GroupName = "preset", Margin = new Thickness(0, 0, 0, 5) };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Checked += (_, _) => { if (!_syncing) Choose(c); }; Presets.Children.Add(b);
        }
        HeroList.ItemsSource = _tiles = Heroes.All.Select(h => new HeroTile { Name = h }).ToArray();
        Load(_s.Current); RefreshSets();
    }

    /// <summary>The faces come from the game's own files, so they need its folder. Until then heroes show their initials.</summary>
    async void LoadFaces()
    {
        if (_facesTried || !Found) return;
        _facesTried = true;
        var dir = Path.GetDirectoryName(_s.Addons)!; var faces = await Task.Run(() => Faces.Read(dir));
        foreach (var t in _tiles) if (faces.TryGetValue(t.Name, out var f)) { t.Face = f; t.Changed(nameof(t.Face)); }
        RefreshHeroes();
    }

    // ---- What is chosen

    void Load(ColourSet set)
    {
        _hero.Clear();
        foreach (var (k, v) in set.Heroes) if (Heroes.All.Contains(k) && Rgb.TryParse(v, out var c)) _hero[k] = c;
        _syncing = true; (set.Glow > 0 ? LookFlat : LookNormal).IsChecked = true; _syncing = false;
        _colour = Rgb.TryParse(set.Colour, out var m) ? m : new Rgb(0, 255, 0);
        HeroList.UnselectAll(); ShowPick(); RefreshHeroes();
    }

    ColourSet Snapshot(string name) => new() { Name = name, Colour = _colour.Hex, Glow = Flat ? 1 : 0, Heroes = _hero.ToDictionary(x => x.Key, x => x.Value.Hex) };
    static bool Same(ColourSet a, ColourSet b) => a.Colour.Equals(b.Colour, StringComparison.OrdinalIgnoreCase) && a.Glow > 0 == b.Glow > 0 && a.Heroes.Count == b.Heroes.Count && a.Heroes.All(x => b.Heroes.GetValueOrDefault(x.Key) == x.Value);

    /// <summary>Gives the picked heroes this colour, or everybody when no hero is picked.</summary>
    void Choose(Rgb c, bool fromPicker = false, bool fromBox = false)
    {
        var sel = Picked;
        if (sel.Count == 0) _colour = c; else foreach (var t in sel) _hero[t.Name] = c;
        _coloursTouched = true;
        if (!fromPicker) ShowPick(fromBox); else ShowColour(c, fromBox);
        RefreshHeroes(); RefreshBar();
    }

    /// <summary>Fills the picker with the colour of the heroes that are picked now.</summary>
    void ShowPick(bool fromBox = false)
    {
        var sel = Picked; var c = sel.Count > 0 && _hero.TryGetValue(sel[0].Name, out var own) ? own : _colour;
        PickFor.Text = sel.Count switch { 0 => "All heroes", 1 => sel[0].Name, 2 => $"{sel[0].Name}, {sel[1].Name}", _ => $"{sel[0].Name} and {sel.Count - 1} more" };
        UseMain.Visibility = sel.Any(t => _hero.ContainsKey(t.Name)) ? Visibility.Visible : Visibility.Collapsed;
        _syncing = true; AllHeroes.IsChecked = sel.Count == 0; _syncing = false;
        var (h, s, v) = Hsv.From(c);
        if (s > 0 && v > 0) _hue = h; if (v > 0) _sat = s; _val = v;
        ShowColour(c, fromBox);
    }

    void ShowColour(Rgb c, bool fromBox)
    {
        _syncing = true;
        Ring.Value = _hue; SatSlider.Value = _sat * 100; ValSlider.Value = _val * 100;
        if (!fromBox) HexBox.Text = c.Hex;
        HexBox.Tag = null; Dress.Paint = Wpf(c); Dress.Flat = Flat;
        LookText.Text = Flat ? "One solid colour, no shadows or glow." : "Light and shadows show on the colour.";
        SatSlider.Background = Blend(Hsv.To(_hue, 0, Math.Max(_val, .3)), Hsv.To(_hue, 1, Math.Max(_val, .3))); ValSlider.Background = Blend(new Rgb(0, 0, 0), Hsv.To(_hue, _sat, 1));
        foreach (RadioButton b in Presets.Children) b.IsChecked = (Rgb)b.Tag == c;
        _syncing = false;
        UseMain.Visibility = Picked.Any(t => _hero.ContainsKey(t.Name)) ? Visibility.Visible : Visibility.Collapsed;
    }
    static LinearGradientBrush Blend(Rgb a, Rgb b) => new(Wpf(a), Wpf(b), 0);

    void Ring_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing) return;
        _hue = Ring.Value % 360; if (_val < .02) (_sat, _val) = (1, 1); else if (_sat < .02) _sat = 1; // on black, white or grey a hue alone would change nothing
        Choose(Hsv.To(_hue, _sat, _val), true);
    }
    void Hsv_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || !IsInitialized) return;
        (_sat, _val) = (SatSlider.Value / 100, ValSlider.Value / 100); Choose(Hsv.To(_hue, _sat, _val), true);
    }
    void Random_Click(object s, RoutedEventArgs e) => Choose(Hsv.To(Random.Shared.NextDouble() * 360, .75 + .25 * Random.Shared.NextDouble(), .85 + .15 * Random.Shared.NextDouble()));
    void Hex_Changed(object s, TextChangedEventArgs e)
    {
        if (_syncing || !IsInitialized) return;
        if (Rgb.TryParse(HexBox.Text, out var c)) Choose(c, false, true); else HexBox.Tag = "bad";
    }
    void Hex_Left(object s, KeyboardFocusChangedEventArgs e) => ShowPick(); // half a code goes back to the colour that is really used

    void Look_Checked(object s, RoutedEventArgs e)
    {
        if (_syncing || !IsInitialized) return;
        _coloursTouched = true; ShowPick(); RefreshHeroes(); RefreshBar();
    }

    // ---- The heroes

    void RefreshHeroes()
    {
        var brushes = new Dictionary<Rgb, Brush>(); // most heroes share one colour
        Brush Of(Rgb c) => brushes.TryGetValue(c, out var b) ? b : brushes[c] = Paint(c);
        foreach (var t in _tiles) { bool own = _hero.TryGetValue(t.Name, out var c); t.Wear(own ? c : _colour, own, Of(own ? c : _colour)); }
        MainPlate.Fill = LogoDot.Fill = Of(_colour);
        HeroCount.Text = _hero.Count == 0 ? "One colour for everybody" : $"{_hero.Count} with their own colour";
        ResetHeroes.Visibility = _hero.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _syncing = true; foreach (var c in SetChips.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<RadioButton>())) c.IsChecked = Same((ColourSet)c.Tag, Snapshot("")); _syncing = false;
    }

    void Hero_Selected(object s, SelectionChangedEventArgs e) => ShowPick();
    void AllHeroes_Checked(object s, RoutedEventArgs e) { if (!_syncing && IsInitialized) HeroList.UnselectAll(); }
    void UseMain_Click(object s, RoutedEventArgs e) => Forget(Picked);
    void TileClear_Click(object s, RoutedEventArgs e) => Forget(new[] { (HeroTile)((Button)s).DataContext });
    void Forget(IEnumerable<HeroTile> tiles) { foreach (var t in tiles) _hero.Remove(t.Name); _coloursTouched = true; ShowPick(); RefreshHeroes(); RefreshBar(); }
    void HeroReset_Click(object s, RoutedEventArgs e)
    {
        var old = new Dictionary<string, Rgb>(_hero); Forget(_tiles);
        Say(Tone.Info, "Every hero has the main colour again.", "Undo", () => { foreach (var (k, v) in old) _hero[k] = v; ShowPick(); RefreshHeroes(); RefreshBar(); });
    }

    static string Letters(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    void Search_Changed(object s, TextChangedEventArgs e)
    {
        var q = Letters(SearchBox.Text);
        foreach (var t in _tiles) { t.Shown = Letters(t.Name).Contains(q) ? Visibility.Visible : Visibility.Collapsed; t.Changed(nameof(t.Shown)); }
        NoHero.Visibility = _tiles.All(t => t.Shown != Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed; NoHero.Text = $"No hero is called \"{SearchBox.Text}\".";
    }
    void Search_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) SearchBox.Clear();
        else if (e.Key == Key.Enter && _tiles.FirstOrDefault(t => t.Shown == Visibility.Visible) is { } t) { HeroList.UnselectAll(); HeroList.SelectedItem = t; HeroList.ScrollIntoView(t); }
        else return;
        e.Handled = true;
    }

    // ---- Saved sets

    void RefreshSets()
    {
        foreach (var g in SetChips.Children.OfType<Grid>().ToList()) SetChips.Children.Remove(g);
        foreach (var (x, i) in _s.Sets.Select((x, i) => (x, i)))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var hex in x.Heroes.Values.Distinct().Where(h => h != x.Colour).Take(3).Prepend(x.Colour)) if (Rgb.TryParse(hex, out var c))
                row.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = Paint(c), Stroke = Res("LineHot"), StrokeThickness = 1, Margin = new Thickness(row.Children.Count == 0 ? 0 : -5, 0, 0, 0) });
            row.Children.Add(new TextBlock { Text = x.Name, Margin = new Thickness(8, 0, 18, 0), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis });
            var use = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "set", Content = row, Tag = x, IsChecked = Same(x, Snapshot("")), ToolTip = x.Name + (x.Heroes.Count > 0 ? $", {x.Heroes.Count} with their own colour" : "") + (x.Glow > 0 ? ", KovaaK's look" : "") };
            System.Windows.Automation.AutomationProperties.SetName(use, x.Name);
            use.Checked += (_, _) => { if (_syncing) return; Load(x); _coloursTouched = true; RefreshBar(); };
            var del = new Button { Style = (Style)FindResource("Clear"), HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 0, 7, 0), ToolTip = "Delete this set" };
            System.Windows.Automation.AutomationProperties.SetName(del, "Delete " + x.Name); int at = i;
            del.Click += (_, _) =>
            {
                _s.Sets.Remove(x); RefreshSets(); Save();
                Say(Tone.Info, $"Deleted \"{x.Name}\".", "Undo", () => { _s.Sets.Insert(Math.Min(at, _s.Sets.Count), x); RefreshSets(); Save(); });
            };
            var g = new Grid { Margin = new Thickness(0, 0, 8, 8) }; g.Children.Add(use); g.Children.Add(del);
            SetChips.Children.Insert(i, g);
        }
    }

    void NameSets(bool on) { SaveSet.Visibility = on ? Visibility.Collapsed : Visibility.Visible; NameSet.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) { SetName.Clear(); NameSet.BringIntoView(); SetName.Focus(); } }
    void SaveSet_Click(object s, RoutedEventArgs e) => NameSets(true);
    void SetNameCancel_Click(object s, RoutedEventArgs e) { NameSets(false); SaveSet.Focus(); }
    void SetName_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) SetNameOk_Click(s, e); else if (e.Key == Key.Escape) SetNameCancel_Click(s, e); }
    void SetNameOk_Click(object s, RoutedEventArgs e)
    {
        var name = SetName.Text.Trim(); if (name == "") { SetName.Focus(); return; }
        int i = _s.Sets.FindIndex(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); var old = i >= 0 ? _s.Sets[i] : null;
        if (old != null) _s.Sets[i] = Snapshot(name); else _s.Sets.Add(Snapshot(name));
        NameSets(false); RefreshSets(); Save(); SaveSet.Focus();
        if (old != null) Say(Tone.Good, $"\"{old.Name}\" has these colours now.", "Undo", () => { _s.Sets[i] = old; RefreshSets(); Save(); }); else Say(Tone.Good, $"Saved as \"{name}\".");
    }

    // ---- In the game

    void ReadColours() { _pack = AddonsNow is string a ? Painter.FindOurs(a) : null; LoadFaces(); }

    static string Describe(Rgb c, int own, bool flat) => char.ToUpperInvariant(NameOf(c)[0]) + NameOf(c)[1..] + (own == 0 ? " for everybody" : $", {own} with their own colour") + (flat ? ", KovaaK's look" : "");
    State ColourState()
    {
        if (_pack == null) return new(_coloursTouched ? Lamp.Changed : Lamp.Off, "Normal colours", false);
        Rgb.TryParse(_pack.Colour, out var c); var heroes = _pack.Heroes.Where(x => Heroes.All.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        bool same = !_pack.Glow && c == _colour && _pack.Flat == Flat && heroes.Count == _hero.Count && heroes.All(x => _hero.TryGetValue(x.Key, out var o) && o == x.Value);
        return new(same ? Lamp.On : Lamp.Changed, Describe(c, heroes.Count, _pack.Flat) + (_pack.Glow ? ", glowing" : ""), true);
    }

    async void ApplyColours()
    {
        var fps = Fps(); bool flat = Flat, bloom = fps.Found && Glowing(); // colours from 2.4 may have turned bloom on: put it back
        if (bloom && GameRunning()) { Say(Tone.Warn, "Close Deadlock first. This turns the old glow off in the video settings, and the game saves its own when it closes."); return; }
        var (dir, colour, per) = (_s.Addons!, _colour, new Dictionary<string, Rgb>(_hero));
        _busy = "Painting…"; RefreshBar();
        try
        {
            Directory.CreateDirectory(dir);
            var r = await Task.Run(() => Painter.Apply(dir, colour, per, flat));
            if (bloom) fps.SetGlow(false);
            _coloursTouched = false; Save();
            var next = GameRunning() ? "Restart Deadlock to see it." : "Start Deadlock to see it.";
            if (r.Overrides.Count > 0) Say(Tone.Warn, $"Painted. {next} {string.Join(", ", r.Overrides)} loads first and changes some of the same files, so those parts keep that mod's look.");
            else Say(Tone.Good, $"Painted. {next}");
        }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, GameRunning() ? "Deadlock is using the old colours. Close the game and apply again." : "Couldn't write the colours: " + ex.Message); }
        finally { _busy = null; ReadAll(); }
    }

    void UndoColours()
    {
        if (AddonsNow is not string a || Painter.FindOurs(a) is not { } p) return;
        if (p.Glow && GameRunning()) { Say(Tone.Warn, "Close Deadlock first. This also turns the glow off in the video settings."); return; }
        try
        {
            var kept = p.Glow ? null : File.ReadAllBytes(p.File); File.Delete(p.File); _coloursTouched = false;
            if (p.Glow && Fps() is { Found: true } f) f.SetGlow(false);
            Say(Tone.Good, "Heroes are back to normal the next time Deadlock starts.", kept == null ? null : "Undo", kept == null ? null : () => Try(() => { if (!File.Exists(p.File) && Painter.FindOurs(a) == null) File.WriteAllBytes(p.File, kept); }, "Couldn't put them back: "));
        }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, GameRunning() ? "Deadlock is using the colours. Close the game and try again." : "Couldn't take the colours out: " + ex.Message); }
    }
}
