using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;

namespace HeroPainter;

public partial class MainWindow
{
    (int W, int H)? _stretch; // chosen on the page, not applied yet
    bool _switched;
    DispatcherTimer? _watch;
    ViewSettings View() => new(_user, _s.Addons, _data);
    static (int W, int H)? Size(string? s) => s?.Split('x') is { Length: 2 } p && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) ? (w, h) : null;

    void ReadView()
    {
        var v = View(); var n = Display.Native;
        _stretch = Size(_s.Stretch);
        RatioSlider.Value = (_s.Stretch == null ? v.OldRatio : null) ?? v.Ratio ?? 16 / 9.0;
        StretchButtons.Children.Clear();
        foreach (var m in Display.Narrow().Select(x => ((int, int)?)x).Prepend(null))
        {
            var b = new Button { Tag = m, Margin = new Thickness(0, 0, 8, 8),
                Content = m is not (int w, int h) ? "Off" : $"{w} × {h}" + (Math.Abs(w * 3 - h * 4) < 8 ? "  (4:3)" : Math.Abs(w * 10 - h * 16) < 16 ? "  (16:10)" : "") };
            b.Click += (_, _) => { _stretch = m; ShowView(); };
            StretchButtons.Children.Add(b);
        }
        KeepHud.IsChecked = _s.KeepHud;
        RatioOld.Visibility = v.OldRatio is double ? Visibility.Visible : Visibility.Collapsed;
        if (v.OldRatio is double o) { RatioOld.Content = $"Yours before ({o:0.00})"; RatioOld.Tag = o.ToString(CultureInfo.InvariantCulture); }
        ViewApply.IsEnabled = v.Found && v.VideoFound;
        ViewUndo.IsEnabled = v.CanUndo || Size(_s.Stretch) != null;
        ViewNow.Text = !v.Found ? "Couldn't find Deadlock's gameinfo.gi. Choose the addons folder first." : !v.VideoFound ? "Couldn't find Deadlock's video settings. Start the game once first."
            : $"In your game now: stretch {(Size(_s.Stretch) is var (sw, sh) ? $"{sw} × {sh}" : "off")}, zoom {(v.Ratio is double r ? $"{r:0.00}" : "normal")}";
        ShowView();
    }

    void ShowView()
    {
        var n = Display.Native; double wide = _stretch is var (w, _) ? (double)n.W / w : 1;
        foreach (Button b in StretchButtons.Children)
            if (Equals(b.Tag, _stretch)) b.SetResourceReference(StyleProperty, "Primary"); else b.ClearValue(StyleProperty);
        StretchHint.Text = _stretch == null ? "Nothing is stretched." : $"Everything in the world looks {(wide - 1) * 100:0}% wider. Keep LockTune open while you play: it switches your main screen when Deadlock starts and back when it closes.";
        PreviewScale.ScaleX = wide; KeepHud.IsEnabled = _stretch != null;
        double r = RatioSlider.Value;
        RatioText.Text = $"{r:0.00}"; RatioHint.Text = Math.Abs(r - 1.78) < 0.02 ? "Normal zoom." : r < 1.78 ? "Zoomed in: things look bigger, and you see less around you." : "Zoomed out: you see more around you, and things look smaller.";
    }

    void Ratio_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (RatioHint != null) ShowView(); }
    void RatioPreset_Click(object s, RoutedEventArgs e) => RatioSlider.Value = double.Parse((string)((Button)s).Tag, CultureInfo.InvariantCulture);

    void ViewApply_Click(object s, RoutedEventArgs e)
    {
        if (GameRunning()) { Say("Close Deadlock first. It saves its own video settings when it closes."); return; }
        if (_stretch is var (tw, th) && !Display.Set(tw, th, true)) { Say($"Your screen doesn't accept {tw} × {th}."); return; }
        try
        {
            var n = Display.Native; string hud = "";
            if (_stretch is var (w, h) && KeepHud.IsChecked == true)
            {
                Directory.CreateDirectory(_s.Addons!);
                hud = $" HUD fix written to {Path.GetFileName(HudFix.Apply(_s.Addons!, (double)w / n.W).File)}.";
            }
            else HudFix.Remove(_s.Addons);
            View().Apply(RatioSlider.Value, _stretch ?? (n.W, n.H));
            _s.Stretch = _stretch is var (a, b) ? $"{a}x{b}" : ""; _s.KeepHud = KeepHud.IsChecked == true; Save();
            ReadView(); Watch();
            Say("View changed." + hud + (_stretch != null ? " Keep LockTune open and start Deadlock." : " Start Deadlock to see it."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { Say("Couldn't change the view: " + ex.Message); }
    }

    void ViewUndo_Click(object s, RoutedEventArgs e)
    {
        if (GameRunning()) { Say("Close Deadlock first, then undo."); return; }
        try
        {
            HudFix.Remove(_s.Addons); View().Undo(); _s.Stretch = ""; Save(); ReadView(); Watch();
            Say("Your old view and window settings are back.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Say("Couldn't undo: " + ex.Message); }
    }

    /// <summary>While a stretch is set: narrow resolution when Deadlock starts, the normal one again when it closes.</summary>
    void Watch()
    {
        if (_testRun) return;
        if (Size(_s.Stretch) == null) { _watch?.Stop(); Unswitch(); return; }
        if (_watch == null) { _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) }; _watch.Tick += (_, _) => Tick(); }
        _watch.Start();
    }
    void Tick()
    {
        bool run = GameRunning();
        if (run && !_switched && Size(_s.Stretch) is var (w, h))
        {
            _switched = true; // set first, so a refused resolution isn't tried again and again
            Say(Display.Set(w, h) ? $"Deadlock is running: main screen at {w} × {h}." : $"Couldn't switch your screen to {w} × {h}.");
        }
        else if (!run && _switched) { Unswitch(); Say("Deadlock closed: your screen is back to normal."); }
    }
    void Unswitch() { if (_switched) { Display.Restore(); _switched = false; } }
}
