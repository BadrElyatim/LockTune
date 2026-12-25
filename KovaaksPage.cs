using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Button = System.Windows.Controls.Button;
using Path = System.IO.Path;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace HeroPainter;

public partial class MainWindow
{
    readonly string _data; readonly string? _user, _kovaaks;
    KovaaksSettings? _k;
    SoundPlayer? _player;

    DeadlockSettings Game() => new(_user, _s.Addons, _data);

    void ReadKovaaks_Click(object s, RoutedEventArgs e) { ReadKovaaks(); if (_k != null) Say("Read your KovaaK's settings again."); }

    void ReadKovaaks()
    {
        try { _k = Kovaaks.Read(_kovaaks!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { _k = null; Say("Couldn't read KovaaK's settings: " + ex.Message); }
        void Tick(System.Windows.Controls.CheckBox b, bool ok) { b.IsEnabled = ok; b.IsChecked = ok; }
        Tick(UseSens, _k?.Sens != null); Tick(UseCross, _k?.Crosshair != null); Tick(UseSounds, _k?.HasSounds == true);
        SensText.Text = _k?.Sens is double v
            ? $"KovaaK's: {_k.SensX:0.#####} on the {_k.SensScale} scale. In Deadlock: {v:0.#####}." + (Math.Abs(_k.YScale - 1) > 0.0005 ? $" Vertical is {_k.YScale:0.###} times that." : "")
            : "Nothing to import.";
        CrossPreview.Children.Clear();
        if (_k?.Crosshair is { } c)
        {
            var size = c.DotSize > 0 ? $"{c.DotSize} px dot" : "";
            var lines = c.Kind == "dot" ? "" : $"lines {c.Width} px wide and {c.Height} px long, gap {c.Gap} px";
            CrossText.Text = $"{_k.CrosshairFile}\n" + string.Join(", ", new[] { size, lines, c.Fill.Hex }.Where(x => x != "")) + (c.DotBorder + c.LineBorder > 0 ? ", black border" : "") +
                (c.Exact ? "" : "\nDeadlock can only draw a dot and four lines, so this shape becomes a dot.");
            DrawCrosshair(c);
        }
        else CrossText.Text = "Nothing to import.";
        SoundRows.Children.Clear();
        foreach (var (name, files) in new[] { ("Body", _k?.Body), ("Head", _k?.Head), ("Kill", _k?.Kill) })
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            bool has = files?.Length > 0;
            var play = new Button { Content = "Play", Padding = new Thickness(12, 3, 12, 3), IsEnabled = has };
            System.Windows.Automation.AutomationProperties.SetName(play, $"Play {name.ToLowerInvariant()} sound");
            if (has) play.Click += (_, _) => Play(files![0]);
            DockPanel.SetDock(play, Dock.Right);
            row.Children.Add(play);
            row.Children.Add(new TextBlock { Text = name, Width = 54, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = has ? string.Join(", ", files!.Select(Path.GetFileNameWithoutExtension)) : "Not set, so Deadlock's own sound stays", Style = (Style)FindResource("DimText"), VerticalAlignment = VerticalAlignment.Center });
            SoundRows.Children.Add(row);
        }
        KovaaksProblems.Text = string.Join("\n", _k?.Problems ?? new());
        KovaaksProblems.Visibility = KovaaksProblems.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        RefreshImport();
    }

    void RefreshImport()
    {
        ImportButton.IsEnabled = _k != null && (UseSens.IsEnabled || UseCross.IsEnabled || UseSounds.IsEnabled);
        UndoImportButton.IsEnabled = Game().CanUndo || (_s.Addons != null && Directory.Exists(_s.Addons) && Painter.FindOurs(_s.Addons, Painter.SoundMarker) != null);
    }

    void DrawCrosshair(Reticle c)
    {
        const double z = 3, mid = 36;
        void Add(Shape s, double w, double h, double x, double y, Rgb col) { s.Width = w * z; s.Height = h * z; s.Fill = Brush(col.Hex); Canvas.SetLeft(s, mid + x * z); Canvas.SetTop(s, mid + y * z); CrossPreview.Children.Add(s); }
        if (c.Kind != "dot")
            for (int pass = c.LineBorder > 0 ? 0 : 1; pass < 2; pass++)
                for (int a = 0; a < 4; a++)
                {
                    double b = pass == 0 ? c.LineBorder : 0, along = a % 2 == 0 ? c.Gap - b : -c.Gap - c.Height - b, across = -c.Width / 2.0 - b, l = c.Height + 2 * b, t = c.Width + 2 * b;
                    if (a < 2) Add(new Rectangle(), l, t, along, across, pass == 0 ? c.Border : c.Fill); else Add(new Rectangle(), t, l, across, along, pass == 0 ? c.Border : c.Fill);
                }
        if (c.DotSize > 0)
        {
            double o = c.DotSize + 2 * c.DotBorder;
            if (c.DotBorder > 0) Add(new Ellipse(), o, o, -o / 2, -o / 2, c.Border);
            Add(new Ellipse(), c.DotSize, c.DotSize, -c.DotSize / 2.0, -c.DotSize / 2.0, c.Fill);
        }
    }

    void Volume_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (VolumeText != null) VolumeText.Text = $"{Volume.Value:0}%"; }

    void Play(string file)
    {
        try { _player?.Stop(); _player = new SoundPlayer(new MemoryStream(Kovaaks.Preview(file, Volume.Value / 100))); _player.Play(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { Say("Couldn't play that sound: " + ex.Message); }
    }

    async void Import_Click(object s, RoutedEventArgs e)
    {
        if (_k is not { } k) return;
        bool sens = UseSens.IsChecked == true, cross = UseCross.IsChecked == true, sounds = UseSounds.IsChecked == true;
        if (!sens && !cross && !sounds) { Say("Tick something to import first."); return; }
        if (GameRunning()) { Say("Close Deadlock first. It saves its own settings when it closes, which would undo the import."); return; }
        var game = Game();
        if ((sens || cross) && !game.Found) { Say("Couldn't find Deadlock's settings. Start the game once, close it, then try again."); return; }
        if (sounds && (_s.Addons == null || !Directory.Exists(Path.GetDirectoryName(_s.Addons)))) { NavFolder.IsChecked = true; Say("Choose Deadlock's addons folder first."); return; }
        ImportButton.IsEnabled = false; Say("Importing…");
        try
        {
            string msg = "";
            if (sens || cross)
            {
                int n = game.Import(k, sens, cross);
                var what = sens && cross ? "Sensitivity and crosshair" : sens ? "Sensitivity" : "Crosshair";
                msg = n > 0 ? what + " imported. " : what + (sens && cross ? " already match. " : " already matches. ");
            }
            if (sounds)
            {
                var (dir, vol) = (_s.Addons!, Volume.Value / 100);
                Directory.CreateDirectory(dir);
                var r = await Task.Run(() => Kovaaks.ApplySounds(dir, k, vol));
                msg += $"Hit sounds written to {Path.GetFileName(r.File)}. " + (r.Overrides.Count > 0 ? $"Note: {string.Join(", ", r.Overrides)} loads first and changes some of the same sounds. " : "");
            }
            Say(msg + "Start Deadlock to use it.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { Say("Import stopped: " + ex.Message); }
        finally { RefreshImport(); }
    }

    void UndoImport_Click(object s, RoutedEventArgs e)
    {
        if (GameRunning()) { Say("Close Deadlock first, then undo."); return; }
        try
        {
            Game().Undo();
            if (_s.Addons != null && Directory.Exists(_s.Addons) && Painter.FindOurs(_s.Addons, Painter.SoundMarker) is { } p) File.Delete(p.File);
            Say("Import undone. Your old Deadlock settings and hit sounds are back.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Say("Couldn't undo everything: " + ex.Message); }
        RefreshImport();
    }
}
