using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace HeroPainter;

/// <summary>Home shows the whole setup at a glance. Settings has the folder and the way back.</summary>
public partial class MainWindow
{
    void ReadHome() => RefreshHome();

    void RefreshHome()
    {
        // The drawing shows what is in the game, not what is only chosen.
        var stretch = Size(_s.Stretch); double wide = Wider(stretch); Rgb main = default; bool painted = _pack != null && Rgb.TryParse(_pack.Colour, out main);
        (HomeStage.Wide, HomeStage.HudWide, HomeStage.Zoom) = (wide, stretch != null && !_s.KeepHud ? wide : 1, _view.Ratio ?? 16 / 9.0);
        (HomeStage.Paint, HomeStage.Flat, HomeStage.Others) = (painted ? Wpf(main) : null, _pack?.Flat == true, painted ? _pack!.Heroes.Values.Take(2).Select(Wpf).ToArray() : null);
        ViewStage.Paint = HomeStage.Paint; ViewStage.Flat = HomeStage.Flat;
        var cross = _cross ?? new Reticle("cross", true, 0, 0, 2, 16, 6, 1, new Rgb(0xF1, 0xEC, 0xE2), new Rgb(0, 0, 0)); // Deadlock's own crosshair, when each hero has their own colours
        HomeStage.Cross = ViewStage.Cross = cross;

        bool off = _modsOn == false && (_pack != null || _soundPack != null || stretch != null);
        HomeProblem.Visibility = !Found || off ? Visibility.Visible : Visibility.Collapsed; HomeProblemButton.Visibility = Found ? Visibility.Collapsed : Visibility.Visible;
        HomeProblemText.Text = !Found ? "LockTune couldn't find Deadlock on this PC. Show it the game's folder to get started." : "Deadlock isn't set up to load mods right now, so hero colours and hit sounds won't show. Start it with your mod manager's modded launch.";
    }
    Reticle? _cross; // the crosshair that is set in Deadlock

    // ---- Settings

    bool _sure; // "Put everything back" was pressed once
    void ReadSettings()
    {
        FolderBox.Text = _s.Addons ?? "Not found yet"; OpenFolder.IsEnabled = AddonsNow != null;
        (FolderIcon.Text, FolderIcon.Foreground, FolderState.Text) = !Found ? ("\uEA39", Res("Bad"), "Deadlock isn't in this folder.") : _modsOn == null ? ("\uE7BA", Res("Accent"), "This doesn't look like Deadlock's addons folder: there is no gameinfo.gi next to it.")
            : _modsOn == false ? ("\uE7BA", Res("Accent"), "Found, but Deadlock isn't set up to load mods. Start it with your mod manager's modded launch.") : ("\uE73E", Res("On"), "Found, and Deadlock loads mods from it.");
        AboutTitle.Text = "LockTune " + Assembly.GetExecutingAssembly().GetName().Version!.ToString(2);
        AskSure(false);
    }

    bool AnythingToUndo => Found && _pages.Any(p => p.State != null && p.State().CanUndo);
    void AskSure(bool on)
    {
        _sure = on; UndoAll.IsEnabled = AnythingToUndo; UndoAll.Content = on ? "Yes, put it back" : "Put everything back"; UndoAllNo.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UndoAll.SetResourceReference(StyleProperty, on ? "Primary" : typeof(System.Windows.Controls.Button));
        UndoAllText.Text = !UndoAll.IsEnabled ? "Nothing from LockTune is in your game." : on ? "This takes out the colours, the stretched view, the FPS settings and everything from KovaaK's." : "Makes Deadlock the way it was before LockTune. Your colours and saved sets stay here in the app.";
    }
    void UndoAllNo_Click(object s, RoutedEventArgs e) { AskSure(false); UndoAll.Focus(); }
    void UndoAll_Click(object s, RoutedEventArgs e)
    {
        if (_busy != null) return;
        if (!_sure) { AskSure(true); return; }
        AskSure(false);
        if (GameRunning()) { Say(Tone.Warn, "Close Deadlock first. It saves its own settings when it closes."); return; }
        try
        {
            foreach (var p in _pages.Where(p => p.State != null && p.State().CanUndo).Reverse()) p.Undo!();
            Say(Tone.Good, "Deadlock is the way it was before LockTune.");
        }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, "Couldn't undo everything: " + ex.Message); }
        ReadAll();
    }

    void Browse_Click(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Choose Deadlock's addons folder (game\\citadel\\addons)" };
        if (Directory.Exists(_s.Addons)) d.InitialDirectory = _s.Addons;
        if (d.ShowDialog(this) == true) UseFolder(d.FolderName);
    }
    void Detect_Click(object s, RoutedEventArgs e) { if (Painter.DetectAddons() is string a) UseFolder(a); else Say(Tone.Bad, "Couldn't find Deadlock. Use \"Choose folder\" and pick game\\citadel\\addons inside it."); }

    void UseFolder(string dir)
    {
        // People pick the folder above it easily, so that is understood too.
        var inside = new[] { ".", @"citadel", @"game\citadel" }.Select(x => Path.GetFullPath(Path.Combine(dir, x))).FirstOrDefault(x => File.Exists(Path.Combine(x, "gameinfo.gi")));
        _s.Addons = inside != null ? Path.Combine(inside, "addons") : dir; _facesTried = false; Save(); ReadAll();
        if (inside != null || File.Exists(Path.Combine(dir, "..", "gameinfo.gi"))) Say(Tone.Good, "Found Deadlock."); else Say(Tone.Warn, "Saved, but this doesn't look like Deadlock's addons folder.");
    }
    void OpenFolder_Click(object s, RoutedEventArgs e) { if (AddonsNow is string a) Process.Start(new ProcessStartInfo(a) { UseShellExecute = true }); }
    void GitHub_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("https://github.com/BadrElyatim/LockTune") { UseShellExecute = true });
}
