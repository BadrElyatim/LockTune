using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Path = System.IO.Path;

namespace HeroPainter;

public partial class MainWindow
{
    readonly string _data; readonly string? _user, _kovaaks;
    KovaaksSettings? _k;
    SoundPlayer? _player;
    PackInfo? _soundPack; // the hit sounds in the game now
    bool _importTouched, _volumeTouched;
    string? _kovaaksSorry; // why KovaaK's settings couldn't be read
    (bool Found, (bool Sens, bool Cross) Mine, (bool Sens, bool Cross) Same, double? SensNow) _import;

    DeadlockSettings Game() => new(_user, _s.Addons, _data);

    /// <summary>The three parts. Mine: LockTune put it in the game. Same: the game has it just like KovaaK's.</summary>
    (CheckBox Switch, string Name, bool Mine, bool Same)[] Parts()
    {
        // Packs from before 3.0 don't say which sounds they hold.
        bool sounds = _soundPack != null && _k != null && (_soundPack.Text.Contains("sounds=") ? _soundPack.Text.EndsWith(Kovaaks.SoundText(_k, Volume.Value / 100)) : !_volumeTouched);
        return new[] { (UseSens, "sensitivity", _import.Mine.Sens, _import.Same.Sens), (UseCross, "crosshair", _import.Mine.Cross, _import.Same.Cross), (UseSounds, "hit sounds", _soundPack != null, sounds) };
    }

    void ReadKovaaks_Click(object s, RoutedEventArgs e)
    {
        _importTouched = _volumeTouched = false; ReadAll();
        if (_kovaaksSorry == null) Say(Tone.Good, "Read your KovaaK's settings again."); else Say(Tone.Bad, _kovaaksSorry);
    }

    void ReadKovaaks()
    {
        try { _k = Kovaaks.Read(_kovaaks!); _kovaaksSorry = null; }
        catch (Exception ex) when (Known(ex)) { _k = null; _kovaaksSorry = "Couldn't read KovaaK's settings: " + ex.Message; }
        ReadImport();
        _syncing = true;
        if (!_volumeTouched && Regex.Match(_soundPack?.Text ?? "", @"^volume=(\d+)$", RegexOptions.Multiline) is { Success: true } m) Volume.Value = double.Parse(m.Groups[1].Value);
        var parts = Parts(); bool before = parts.Any(p => p.Mine); // the switches show what came over before, or everything the first time
        foreach (var (p, ok) in parts.Zip(new[] { _k?.Sens != null, _k?.Crosshair != null, _k?.HasSounds == true }))
        {
            p.Switch.IsEnabled = ok;
            if (!ok) p.Switch.IsChecked = false; else if (!_importTouched) p.Switch.IsChecked = !before || p.Mine || p.Same;
        }
        _syncing = false;

        SensValue.Text = _k?.Sens is double v ? $"{v:0.#####}" : "–";
        SensText.Text = _k?.Sens == null ? "KovaaK's has no sensitivity that can be used." : (_k.SensScale == "Deadlock" ? "The same number as in KovaaK's." : $"From {_k.SensX:0.#####} on KovaaK's {_k.SensScale} scale.") +
            (Math.Abs(_k.YScale - 1) > 0.0005 ? $" Vertical is {_k.YScale:0.###} times that." : "") + (!_import.Same.Sens && _import.SensNow is double now ? $" Deadlock has {now:0.#####} now." : "");
        CrossPreview.Cross = _k?.Crosshair;
        if (_k?.Crosshair is { } c)
        {
            var size = c.DotSize > 0 ? $"{c.DotSize} px dot" : "";
            var lines = c.Kind == "dot" ? "" : $"lines {c.Width} px wide and {c.Height} px long, gap {c.Gap} px";
            CrossText.Text = $"{Path.GetFileNameWithoutExtension(_k.CrosshairFile)}\n" + string.Join(", ", new[] { size, lines, c.Fill.Hex }.Where(x => x != "")) + (c.DotBorder + c.LineBorder > 0 ? ", black border" : "") +
                (c.Exact ? "" : "\nDeadlock can only draw a dot and four lines, so this shape becomes a dot.");
        }
        else CrossText.Text = "KovaaK's has no crosshair that can be used.";
        SoundRows.Children.Clear();
        foreach (var (name, files) in new[] { ("Body", _k?.Body), ("Head", _k?.Head), ("Kill", _k?.Kill) })
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; bool has = files?.Length > 0;
            var play = new Button { Padding = new Thickness(10, 9, 10, 9), IsEnabled = has, ToolTip = $"Play the {name.ToLowerInvariant()} sound" }; Ui.SetIcon(play, "\uE768");
            System.Windows.Automation.AutomationProperties.SetName(play, $"Play {name.ToLowerInvariant()} sound");
            if (has) play.Click += (_, _) => Play(files![0]);
            row.Children.Add(play);
            row.Children.Add(new TextBlock { Text = name, Width = 46, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = has ? string.Join(", ", files!.Select(Path.GetFileNameWithoutExtension)) : "Not set, so Deadlock's own sound stays", Style = (Style)FindResource("DimText"), VerticalAlignment = VerticalAlignment.Center });
            SoundRows.Children.Add(row);
        }
        KovaaksProblemText.Text = _kovaaksSorry ?? string.Join("\n", _k?.Problems ?? new());
        KovaaksProblems.Visibility = KovaaksProblemText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>What Deadlock has now, compared with KovaaK's.</summary>
    void ReadImport()
    {
        var g = Game(); _soundPack = AddonsNow is string a ? Painter.FindOurs(a, Painter.SoundMarker) : null;
        var now = g.Now(); _cross = now.Crosshair;
        _import = (g.Found, g.Mine, (_k?.Sens != null && g.Found && g.Same(_k, true, false), _k?.Crosshair != null && g.Found && g.Same(_k, false, true)), now.Sens);
    }

    void Import_Changed(object s, RoutedEventArgs e) { if (_syncing) return; _importTouched = true; RefreshBar(); }

    static string List(IEnumerable<string> names) { var l = names.ToList(); var t = l.Count < 2 ? string.Concat(l) : string.Join(", ", l.SkipLast(1)) + " and " + l[^1]; return char.ToUpperInvariant(t[0]) + t[1..]; }

    State KovaaksState()
    {
        var parts = Parts(); bool undo = parts.Any(p => p.Mine); int same = parts.Count(p => p.Same);
        var now = same == 0 ? "Nothing from KovaaK's" : List(parts.Where(p => p.Same).Select(p => p.Name)) + (undo ? " from KovaaK's" : (same > 1 || parts[2].Same ? " are" : " is") + " already the same");
        if (undo && same == 3) now = "Everything from KovaaK's";
        if (_k == null || parts.All(p => !p.Switch.IsEnabled)) return new(undo ? Lamp.On : Lamp.Off, now, undo, "KovaaK's has nothing saved that can be imported.");
        if (Found && !_import.Found && UseSounds.IsChecked != true) return new(Lamp.Off, now, undo, "Couldn't find Deadlock's settings. Start the game once first.");
        if (!parts.Any(p => p.Mine || p.Switch.IsChecked == true)) return new(Lamp.Off, now, false, Nothing: true);
        bool done = parts.All(p => !p.Switch.IsEnabled || (p.Switch.IsChecked == true ? p.Same : !p.Mine));
        return new(done ? Lamp.On : undo || _importTouched ? Lamp.Changed : Lamp.Off, now, undo);
    }

    void Volume_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText == null) return;
        VolumeText.Text = $"{Volume.Value:0}%"; if (!_syncing && _k != null) { _importTouched = _volumeTouched = true; RefreshBar(); }
    }

    void Play(string file)
    {
        try { _player?.Stop(); _player = new SoundPlayer(new MemoryStream(Kovaaks.Preview(file, Volume.Value / 100))); _player.Play(); }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, "Couldn't play that sound: " + ex.Message); }
    }

    /// <summary>Brings over the parts that are on, and puts back the ones that were turned off.</summary>
    async void ApplyKovaaks()
    {
        if (_k is not { } k) return;
        var parts = Parts(); var game = Game();
        bool[] on = parts.Select(p => p.Switch.IsChecked == true).ToArray(), off = parts.Select(p => p.Mine && p.Switch.IsEnabled && p.Switch.IsChecked != true).ToArray();
        if ((on[0] || on[1]) && !game.Found) { Say(Tone.Warn, "Couldn't find Deadlock's settings. Start the game once, close it, then try again."); return; }
        _busy = "Importing…"; RefreshBar();
        try
        {
            if (off[0] || off[1]) game.Undo(off[0], off[1]);
            if (off[2]) File.Delete(_soundPack!.File);
            if (on[0] || on[1]) game.Import(k, on[0], on[1]);
            string note = "";
            if (on[2])
            {
                var (dir, vol) = (_s.Addons!, Volume.Value / 100);
                Directory.CreateDirectory(dir);
                var r = await Task.Run(() => Kovaaks.ApplySounds(dir, k, vol));
                if (r.Overrides.Count > 0) note = $" {string.Join(", ", r.Overrides)} loads first and changes some of the same sounds.";
            }
            _importTouched = _volumeTouched = false;
            var gone = parts.Where((_, i) => off[i]).Select(p => p.Name).ToList();
            if (gone.Count > 0 && parts.Where((p, i) => on[i] && !p.Same).Count() == 0) Say(Tone.Good, $"{List(gone)} {(gone.Count > 1 || off[2] ? "are" : "is")} back to normal.");
            else Say(note == "" ? Tone.Good : Tone.Warn, "Imported. Start Deadlock to use it." + note);
        }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, "The import stopped: " + ex.Message); }
        finally { _busy = null; ReadAll(); }
    }

    void UndoKovaaks()
    {
        Game().Undo();
        if (AddonsNow is string a && Painter.FindOurs(a, Painter.SoundMarker) is { } p) File.Delete(p.File);
        _importTouched = _volumeTouched = false; Say(Tone.Good, "Your old Deadlock settings and hit sounds are back.");
    }
}
