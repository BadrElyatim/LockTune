using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CheckBox = System.Windows.Controls.CheckBox;

namespace HeroPainter;

public partial class MainWindow
{
    /// <summary>True when the colours in the game are ones that glow.</summary>
    bool Glowing() => Directory.Exists(_s.Addons) && Painter.FindOurs(_s.Addons!)?.Glow == true;
    FpsSettings Fps() => new(_user, _s.Addons, _data);

    void ReadFps()
    {
        FpsBasic.Children.Clear(); FpsLooks.Children.Clear();
        var f = Fps(); FpsApply.IsEnabled = f.Found; FpsUndo.IsEnabled = false;
        if (!f.Found) { FpsNow.Text = "Couldn't find Deadlock's settings. Choose the addons folder and start the game once first."; return; }
        var (on, mine) = (f.On(), f.Mine);
        if (SoundCap.Installed(_s.Addons)) { on.Add(FpsSettings.Sound); mine.Add(FpsSettings.Sound); }
        FpsUndo.IsEnabled = mine.Count > 0;
        foreach (var o in FpsSettings.All)
        {
            bool other = on.Contains(o.Id) && !mine.Contains(o.Id); // set in the game's menu or by another config
            var box = new CheckBox { Content = o.Name + (other ? "  (already on)" : ""), Tag = o.Id, Style = (Style)FindResource("Tick"), IsEnabled = !other, HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                IsChecked = other || mine.Contains(o.Id) || (mine.Count == 0 && o.Recommended) };
            var p = o.Recommended ? FpsBasic : FpsLooks;
            p.Children.Add(box);
            p.Children.Add(new TextBlock { Text = o.Info, Style = (Style)FindResource("DimText"), Margin = new Thickness(26, 2, 0, 10) });
        }
        FpsNow.Text = $"In your game now: {on.Count} of {FpsSettings.All.Length} on" + (mine.Count > 0 ? $", {mine.Count} of them from LockTune." : ".");
    }

    /// <summary>After a game update the sound pack is made again from the new files, before the game starts.</summary>
    async void RefreshSoundCap()
    {
        if (GameRunning() || _s.Addons is not string a || !Directory.Exists(a)) return;
        try { if (await System.Threading.Tasks.Task.Run(() => SoundCap.Refresh(a))) Say("Deadlock was updated, so the sound setting was updated too."); }
        catch (InvalidDataException) { Say("Deadlock's update changed how sounds work, so \"Fewer sound updates\" was turned off."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Say("Couldn't check the sound setting: " + ex.Message); }
    }

    void FpsApply_Click(object s, RoutedEventArgs e)
    {
        if (GameRunning()) { Say("Close Deadlock first. It saves its own settings when it closes."); return; }
        try
        {
            var ids = FpsBasic.Children.OfType<CheckBox>().Concat(FpsLooks.Children.OfType<CheckBox>()).Where(b => b.IsChecked == true && b.IsEnabled).Select(b => (string)b.Tag).ToList();
            int n = Fps().Apply(ids, Glowing()); string note = "";
            if (ids.Contains(FpsSettings.Sound))
            {
                Directory.CreateDirectory(_s.Addons!);
                var r = SoundCap.Apply(_s.Addons!); n++;
                if (r.Overrides.Count > 0) note = $" {string.Join(", ", r.Overrides)} changes the same sounds and loads first, so that mod's version is used.";
            }
            else SoundCap.Remove(_s.Addons);
            ReadFps();
            Say(n == 0 ? "Nothing to change." : $"{Plural(n, "FPS setting")} on. Start Deadlock to use {(n == 1 ? "it" : "them")}." + note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { Say("Couldn't change the settings: " + ex.Message); }
    }

    void FpsUndo_Click(object s, RoutedEventArgs e)
    {
        if (GameRunning()) { Say("Close Deadlock first, then undo."); return; }
        try { Fps().Apply(Array.Empty<string>(), Glowing()); SoundCap.Remove(_s.Addons); ReadFps(); Say("Your old settings are back."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Say("Couldn't undo: " + ex.Message); }
    }
}
