using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;

namespace HeroPainter;

public partial class MainWindow
{
    (int W, int H)? _stretch; // chosen on the page, not applied yet
    bool _viewTouched;        // something on the page was changed since it was read
    bool _switched;           // the screen has the narrow resolution right now
    (bool Found, bool Video, bool CanUndo, double? Ratio) _view;
    readonly List<((int W, int H)? Size, RadioButton Button)> _sizes = new();
    ((int W, int H, int Hz) Screen, List<(int W, int H)> List) _narrow = (default, new()); // asking Windows takes a moment, so only once for each screen
    ViewSettings View() => new(_user, _s.Addons, _data);
    static (int W, int H)? Size(string? s) => s?.Split('x') is { Length: 2 } p && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) ? (w, h) : null;
    static double Wider((int W, int H)? s) => s is var (w, _) ? (double)Display.Native.W / w : 1;

    void ReadView()
    {
        var v = View(); _view = (v.Found, v.VideoFound, v.CanUndo || Size(_s.Stretch) != null, v.Ratio);
        if (_viewTouched) return;
        _stretch = Size(_s.Stretch); var n = Display.Native; _syncing = true;
        RatioSlider.Value = (_s.Stretch == null ? v.OldRatio : null) ?? v.Ratio ?? 16 / 9.0;
        if (_narrow.Screen != n) _narrow = (n, Display.Narrow());
        var list = _narrow.List.Select(x => ((int W, int H)?)x).Prepend(null).ToList();
        if (_stretch != null && !list.Contains(_stretch)) list.Add(_stretch); // set on another screen
        if (!list.SequenceEqual(_sizes.Select(x => x.Size))) { _sizes.Clear(); StretchChoices.Children.Clear(); }
        foreach (var m in list.Skip(_sizes.Count))
        {
            var (w, h) = m ?? (n.W, n.H);
            var b = new RadioButton { Style = (Style)FindResource("PickRow"), GroupName = "stretch", Tag = Math.Round(17.0 * w / h), Content = m == null ? "No stretch" : $"{w} × {h}" };
            Ui.SetMore(b, m == null ? $"{w} × {h}, your normal screen" : (Math.Abs(w * 3 - h * 4) < 8 ? "4:3, " : Math.Abs(w * 10 - h * 16) < 16 ? "16:10, " : "") + $"{(Wider(m) - 1) * 100:0}% wider");
            b.Checked += (_, _) => { if (_syncing) return; _stretch = m; ViewChanged(); };
            StretchChoices.Children.Add(b); _sizes.Add((m, b));
        }
        foreach (var (size, b) in _sizes) b.IsChecked = size == _stretch;
        KeepHud.IsChecked = _s.KeepHud;
        RatioOld.Visibility = v.OldRatio is double ? Visibility.Visible : Visibility.Collapsed;
        if (v.OldRatio is double o) { RatioOld.Content = $"Yours before ({o:0.00})"; RatioOld.Tag = o.ToString(CultureInfo.InvariantCulture); }
        _syncing = false; ShowView();
    }

    void ViewChanged() { if (_syncing) return; _viewTouched = true; ShowView(); RefreshBar(); }

    void ShowView()
    {
        double wide = Wider(_stretch), r = RatioSlider.Value; bool keep = KeepHud.IsChecked == true;
        (ViewStage.Wide, ViewStage.HudWide, ViewStage.Zoom) = (wide, keep ? 1 : wide, r);
        RatioText.Text = $"{r:0.00}";
        RatioHint.Text = Math.Abs(r - 1.78) < 0.02 ? "The game's normal zoom." : r < 1.78 ? "Zoomed in: things look bigger, and you see less around you." : "Zoomed out: you see more around you, and things look smaller.";
        KeepHud.IsEnabled = _stretch != null; StretchNote.Visibility = _stretch != null ? Visibility.Visible : Visibility.Collapsed;
        HudHint.Text = _stretch == null ? "Only needed when the screen is stretched." : keep ? "The map, health and items keep their normal shape." : "The map, health and items get stretched too.";
    }

    void Ratio_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (HudHint != null) ViewChanged(); }
    void KeepHud_Changed(object s, RoutedEventArgs e) => ViewChanged();
    void RatioPreset_Click(object s, RoutedEventArgs e) => RatioSlider.Value = double.Parse((string)((Button)s).Tag, CultureInfo.InvariantCulture);

    static string Describe((int W, int H)? stretch, double? ratio) =>
        (stretch is var (w, h) ? $"{w} × {h}" : "No stretch") + (ratio is double r && Math.Abs(r - 1.78) >= 0.02 ? $", zoom {r:0.00}" : ", normal zoom");
    State ViewState()
    {
        var now = Size(_s.Stretch); var text = Describe(now, _view.Ratio);
        if (Found && !_view.Found) return new(Lamp.Off, text, false, "Couldn't find Deadlock's gameinfo.gi. Choose the right folder in Settings.");
        if (Found && !_view.Video) return new(Lamp.Off, text, false, "Couldn't find Deadlock's video settings. Start the game once first.");
        bool same = _stretch == now && (_stretch == null || KeepHud.IsChecked == true == _s.KeepHud) && Math.Abs(RatioSlider.Value - (_view.Ratio ?? 16 / 9.0)) < 0.006;
        return new(!same ? Lamp.Changed : now != null || _view.CanUndo ? Lamp.On : Lamp.Off, text, _view.CanUndo, Nothing: same);
    }

    void ApplyView()
    {
        if (_stretch is var (tw, th) && !Display.Set(tw, th, true)) { Say(Tone.Bad, $"Your screen doesn't accept {tw} × {th}. Pick another size."); return; }
        var n = Display.Native; bool keep = KeepHud.IsChecked == true;
        if (_stretch is var (w, _) && keep) { Directory.CreateDirectory(_s.Addons!); HudFix.Apply(_s.Addons!, (double)w / n.W); } else HudFix.Remove(_s.Addons);
        View().Apply(RatioSlider.Value, _stretch ?? (n.W, n.H));
        _s.Stretch = _stretch is var (a, b) ? $"{a}x{b}" : ""; _s.KeepHud = keep; _viewTouched = false; Save(); Watch();
        Say(Tone.Good, _stretch != null ? "Stretched. Keep LockTune open and start Deadlock." : "View changed. Start Deadlock to see it.");
    }

    void UndoView()
    {
        HudFix.Remove(_s.Addons); View().Undo(); _s.Stretch = ""; _viewTouched = false; Save(); Watch();
        Say(Tone.Good, "Your old view and window settings are back.");
    }

    /// <summary>While a stretch is set: narrow resolution when Deadlock starts, the normal one again when it closes.</summary>
    void Watch()
    {
        _pulse.Interval = TimeSpan.FromSeconds(!_testRun && Size(_s.Stretch) != null ? 0.5 : 1);
        if (Size(_s.Stretch) == null) Unswitch();
    }
    void Tick(bool open)
    {
        if (_testRun) return;
        if (open && !_switched && Size(_s.Stretch) is var (w, h))
        {
            _switched = true; // set first, so a refused resolution isn't tried again and again
            if (Display.Set(w, h)) Say(Tone.Info, $"Deadlock is running, so your main screen is at {w} × {h}. Keep LockTune open."); else Say(Tone.Bad, $"Couldn't switch your screen to {w} × {h}.");
        }
        else if (!open && _switched) { Unswitch(); Say(Tone.Info, "Deadlock closed. Your screen is back to normal."); }
    }
    void Unswitch() { if (_switched) { Display.Restore(); _switched = false; } }
}
