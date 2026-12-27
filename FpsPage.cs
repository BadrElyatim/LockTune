using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CheckBox = System.Windows.Controls.CheckBox;

namespace HeroPainter;

public partial class MainWindow
{
    HashSet<string> _fpsOn = new(), _fpsMine = new(); // on in the game; and which of those LockTune turned on
    bool _fpsFound, _fpsTouched;

    /// <summary>True when the colours in the game are ones that glow.</summary>
    bool Glowing() => AddonsNow is string a && Painter.FindOurs(a)?.Glow == true;
    FpsSettings Fps() => new(_user, _s.Addons, _data);
    IEnumerable<CheckBox> FpsCards => FpsBasic.Children.OfType<CheckBox>().Concat(FpsLooks.Children.OfType<CheckBox>());
    HashSet<string> FpsChosen => FpsCards.Where(b => b.IsChecked == true && b.IsEnabled).Select(b => (string)b.Tag).ToHashSet();

    void ReadFps()
    {
        var f = Fps(); _fpsFound = f.Found; (_fpsOn, _fpsMine) = _fpsFound ? (f.On(), f.Mine) : (new(), new());
        if (_fpsFound && SoundCap.Installed(_s.Addons)) { _fpsOn.Add(FpsSettings.Sound); _fpsMine.Add(FpsSettings.Sound); }
        if (!FpsCards.Any())
            foreach (var o in FpsSettings.All)
            {
                var card = new CheckBox { Style = (Style)FindResource("SwitchCard"), Content = o.Name, Tag = o.Id, Margin = new Thickness(6, 5, 6, 5) };
                Ui.SetMore(card, o.Info); ToolTipService.SetShowOnDisabled(card, true); card.Checked += FpsChanged; card.Unchecked += FpsChanged;
                (o.Recommended ? FpsBasic : FpsLooks).Children.Add(card);
            }
        else if (_fpsTouched) return;
        _syncing = true;
        foreach (var card in FpsCards)
        {
            var o = FpsSettings.All.First(x => x.Id == (string)card.Tag); bool mine = _fpsMine.Contains(o.Id), other = _fpsOn.Contains(o.Id) && !mine; // other: set in the game's menu or by another config
            card.IsEnabled = !other; card.IsChecked = other || mine || _fpsMine.Count == 0 && o.Recommended;
            card.ToolTip = other ? "This is already on through the game's own menu or another config" : null;
        }
        _syncing = false;
    }

    void FpsChanged(object s, RoutedEventArgs e) { if (_syncing) return; _fpsTouched = true; RefreshBar(); }
    void FpsBest_Click(object s, RoutedEventArgs e)
    {
        _syncing = true; foreach (var b in FpsCards.Where(b => b.IsEnabled)) b.IsChecked = FpsSettings.All.First(o => o.Id == (string)b.Tag).Recommended;
        _syncing = false; FpsChanged(s, e);
    }

    State FpsState()
    {
        var text = $"{_fpsOn.Count} of {FpsSettings.All.Length} {(_fpsMine.Count == 0 && _fpsOn.Count > 0 ? "already " : "")}on";
        if (Found && !_fpsFound) return new(Lamp.Off, "No settings found", false, "Couldn't find Deadlock's settings. Start the game once first.");
        bool same = FpsChosen.SetEquals(_fpsMine);
        return new(same ? _fpsMine.Count > 0 ? Lamp.On : Lamp.Off : _fpsMine.Count > 0 || _fpsTouched ? Lamp.Changed : Lamp.Off, text, _fpsMine.Count > 0, Nothing: same);
    }

    /// <summary>After a game update the sound pack is made again from the new files, before the game starts.</summary>
    async void RefreshSoundCap()
    {
        if (GameRunning() || AddonsNow is not string a) return;
        try { if (await Task.Run(() => SoundCap.Refresh(a))) Say(Tone.Info, "Deadlock was updated, so the sound setting was updated too."); }
        catch (InvalidDataException) { Say(Tone.Warn, "Deadlock's update changed how sounds work, so \"Fewer sound updates\" was turned off."); ReadAll(); }
        catch (Exception ex) when (Known(ex)) { Say(Tone.Bad, "Couldn't check the sound setting: " + ex.Message); }
    }

    void ApplyFps()
    {
        var ids = FpsChosen; int n = Fps().Apply(ids, Glowing()); string note = "";
        if (ids.Contains(FpsSettings.Sound))
        {
            Directory.CreateDirectory(_s.Addons!);
            var r = SoundCap.Apply(_s.Addons!); n++;
            if (r.Overrides.Count > 0) note = $" {string.Join(", ", r.Overrides)} changes the same sounds and loads first, so that mod's version is used.";
        }
        else SoundCap.Remove(_s.Addons);
        _fpsTouched = false;
        Say(note == "" ? Tone.Good : Tone.Warn, n == 0 ? "LockTune's FPS settings are off." : $"{Plural(n, "setting")} on. Start Deadlock to use {(n == 1 ? "it" : "them")}." + note);
    }

    void UndoFps()
    {
        Fps().Apply(Array.Empty<string>(), Glowing()); SoundCap.Remove(_s.Addons); _fpsTouched = false;
        Say(Tone.Good, "Your old settings are back.");
    }
}
