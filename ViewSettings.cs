using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HeroPainter;

/// <summary>
/// The zoom of the 3D view (r_aspectratio in gameinfo.gi) and the window mode and resolution (video.txt).
/// r_aspectratio never stretches anything: the game corrects the shape, so only the field of view changes.
/// </summary>
public sealed class ViewSettings
{
    const string Key = "r_aspectratio";
    readonly string? _info, _video; readonly string _undo;

    public ViewSettings(string? userDir, string? addons, string dataDir)
    {
        _info = addons == null ? null : Path.Combine(Path.GetDirectoryName(addons) ?? "", "gameinfo.gi");
        _video = userDir == null ? null : Path.Combine(userDir, "local", "cfg", "video.txt");
        _undo = Path.Combine(dataDir, "view_undo.json");
    }

    public bool Found => File.Exists(_info);
    public bool VideoFound => File.Exists(_video);
    public bool CanUndo => File.Exists(_undo);
    static string? Get(string file, string key) => DeadlockSettings.Find(file, key).Match(File.ReadAllText(file, Encoding.Latin1)) is { Success: true } m ? m.Value : null;
    public double? Ratio => Found && double.TryParse(Get(_info!, Key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    /// <summary>The zoom from before Hero Painter changed it.</summary>
    public double? OldRatio => CanUndo && (JsonSerializer.Deserialize<List<DeadlockSettings.Change>>(File.ReadAllText(_undo)) ?? new()).FirstOrDefault(x => x.Key == Key) is { } c
        && double.TryParse(c.Old, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    public int Apply(double ratio, (int W, int H)? borderless)
    {
        var done = new List<DeadlockSettings.Change>(); var v = ratio.ToString("0.00", CultureInfo.InvariantCulture);
        if (Get(_info!, Key) == null) { Insert(v); done.Add(new(_info!, Key, "")); }
        else if (Ratio is not double r || Math.Abs(r - ratio) > 0.001) done.AddRange(DeadlockSettings.Write(_info!, new[] { (Key, v) }));
        Log(done);
        if (borderless is { } b && VideoFound)
        {
            var w = DeadlockSettings.Write(_video!, new[] { ("setting.fullscreen", "0"), ("setting.coop_fullscreen", "1"), ("setting.nowindowborder", "1"), ("setting.defaultres", $"{b.W}"), ("setting.defaultresheight", $"{b.H}") });
            Log(w); done.AddRange(w);
        }
        return done.Count;
    }

    // Only the first change of each value is kept, so undo goes back to before Hero Painter.
    void Log(List<DeadlockSettings.Change> done)
    {
        if (done.Count == 0) return;
        var log = CanUndo ? JsonSerializer.Deserialize<List<DeadlockSettings.Change>>(File.ReadAllText(_undo)) ?? new() : new();
        log.AddRange(done.Where(d => !log.Any(o => o.File == d.File && o.Key == d.Key)).ToList());
        Directory.CreateDirectory(Path.GetDirectoryName(_undo)!); File.WriteAllText(_undo, JsonSerializer.Serialize(log));
    }

    void Insert(string v)
    {
        var t = File.ReadAllText(_info!, Encoding.Latin1);
        var m = Regex.Match(t, @"^[ \t]*""?ConVars""?[^\r\n{]*\r?\n?[ \t]*\{[^\r\n]*(\r?\n)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success) throw new InvalidDataException("gameinfo.gi has no ConVars section.");
        Save(t.Insert(m.Index + m.Length, $"\t\t\"{Key}\"\t\t\"{v}\"{m.Groups[1].Value}"));
    }
    void Save(string t) { File.WriteAllText(_info + ".new", t, Encoding.Latin1); File.Move(_info + ".new", _info!, true); }

    public void Undo()
    {
        if (!CanUndo) return;
        foreach (var g in (JsonSerializer.Deserialize<List<DeadlockSettings.Change>>(File.ReadAllText(_undo)) ?? new()).GroupBy(x => x.File).Where(g => File.Exists(g.Key)))
        {
            DeadlockSettings.Write(g.Key, g.Where(x => x.Old != "").Select(x => (x.Key, x.Old)));
            if (g.Any(x => x.Old == "" && x.Key == Key) && g.Key == _info)
                Save(new Regex($@"^[ \t]*""{Key}""[ \t]+""[^""]*""[ \t]*\r?\n", RegexOptions.Multiline).Replace(File.ReadAllText(_info!, Encoding.Latin1), "", 1));
        }
        File.Delete(_undo);
    }
}
