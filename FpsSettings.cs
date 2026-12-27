using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HeroPainter;

/// <summary>One line on the Max FPS page. Values starting with "setting." are in video.txt, the others in gameinfo.gi.</summary>
/// <param name="Saved">Also change it in machine_convars.vcfg: the game keeps its own saved value there, which counts more than gameinfo.gi.</param>
public sealed record FpsOption(string Id, string Name, string Info, bool Recommended, bool Saved, params (string Key, string Value)[] Values);

/// <summary>Settings that make Deadlock lighter. None of them is marked as a cheat by the game.</summary>
public sealed class FpsSettings
{
    /// <summary>This one is a small pack (SoundCap), not a value in a file.</summary>
    public const string Sound = "sound";

    /// <summary>Colours only get a halo with the game's bloom on. The Colour page turns this on, last, so it wins over "Lowest video settings".</summary>
    public const string Glow = "glow";
    static readonly FpsOption Bloom = new(Glow, "", "", false, false,
        ("setting.r_effects_bloom", "true"), ("setting.r_post_bloom", "true"), ("r_effects_bloom", "1"), ("r_post_bloom", "1"), ("mat_tonemap_bloom_scale", "-1"));

    public static readonly FpsOption[] All =
    {
        new("limit", "No FPS limit", "Removes the cap on frames per second during a match.", true, true, ("fps_max", "0")),
        new("video", "Lowest video settings", "Shadows, fog, bloom and shader quality at their lowest. Resolution and upscaling stay as they are.", true, false,
            ("setting.mat_vsync", "0"), ("setting.r_citadel_shadow_quality", "0"), ("setting.r_citadel_ssao_quality", "0"), ("setting.r_citadel_fog_quality", "0"),
            ("setting.r_effects_bloom", "false"), ("setting.r_post_bloom", "false"), ("setting.r_depth_of_field", "false"), ("setting.r_arealights", "false"),
            ("setting.r_citadel_shader_quality", "0"), ("setting.r_dashboard_render_quality", "0")),
        new("lights", "No light shadows", "Lamps and effects light the map more simply.", true, false,
            ("lb_enable_shadow_casting", "0"), ("r_citadel_shadow_quality", "0"), ("r_ssao", "0"), ("r_citadel_disable_particle_lights", "true")),
        new("clutter", "No grass or clutter", "Removes grass and small props on the ground.", true, false, ("r_grass_quality", "0"), ("sc_clutter_enable", "false")),
        new("effects", "Lighter effects", "Uses simpler particles when a fight gets heavy, and no splashes or menu blur.", true, false,
            ("cl_particle_fallback_base", "5"), ("cl_particle_fallback_multiplier", "10"), ("cl_show_splashes", "0"), ("panorama_disable_blur", "true")),
        new(Sound, "Fewer sound updates", "Playing sounds update about 60 times a second instead of every frame. New sounds still start right away.", true, false),
        new("ragdolls", "No ragdolls", "Bodies don't fall around after a kill.", true, true, ("cl_ragdoll_limit", "0")),
        new("cloth", "No cloth movement", "Coats and capes stay stiff. The biggest gain in our test: about 4%.", true, false, ("cloth_update", "false")),
        new("lines", "No lines on health bars", "Hides the small lines that mark every 250 health.", false, false, ("citadel_unit_status_breakpoint_line_small_amt", "1000000")),
        new("scale", "Lower 3D resolution (75%)", "Blurrier. Only helps with a weak graphics card: no gain with an RTX 4070 SUPER.", false, false, ("setting.mat_viewportscale", "0.75")),
    };

    /// <param name="Old">The values before, in file order; empty when the line was added.</param>
    sealed record Change(string Id, string File, string Key, string New, string[] Old);

    readonly string _info, _video, _machine, _undo;
    public FpsSettings(string? userDir, string? addons, string dataDir)
    {
        _info = addons == null ? "" : Path.Combine(Path.GetDirectoryName(addons) ?? "", "gameinfo.gi");
        _video = userDir == null ? "" : Path.Combine(userDir, "local", "cfg", "video.txt");
        _machine = userDir == null ? "" : Path.Combine(userDir, "local", "cfg", "machine_convars.vcfg");
        _undo = Path.Combine(dataDir, "fps_undo.json");
    }

    public bool Found => File.Exists(_info) && File.Exists(_video);
    public bool CanUndo => File.Exists(_undo);
    List<Change> Log => CanUndo ? JsonSerializer.Deserialize<List<Change>>(File.ReadAllText(_undo)) ?? new() : new();
    public HashSet<string> Mine => Log.Select(c => c.Id).Where(i => i != Glow).ToHashSet();

    // Latin-1 keeps every byte of the file as it was.
    static string Read(string f) => File.ReadAllText(f, Encoding.Latin1);
    static void Save(string f, string t) { File.WriteAllText(f + ".new", t, Encoding.Latin1); File.Move(f + ".new", f, true); }
    static Regex Line(string key) => new($@"(?<=^[ \t]*""{Regex.Escape(key)}""[ \t]+"")[^""\r\n]*", RegexOptions.Multiline);
    static string Norm(string v) => v.ToLowerInvariant() switch { "false" => "0", "true" => "1", var x => x };

    IEnumerable<(string File, string Key, string Value)> Targets(FpsOption o)
    {
        foreach (var (k, v) in o.Values)
        {
            yield return (k.StartsWith("setting.") ? _video : _info, k, v);
            if (o.Saved && File.Exists(_machine)) yield return (_machine, k, v);
        }
    }

    // A line that video.txt or machine_convars.vcfg doesn't have is one this version of the game doesn't use, so it doesn't count.
    bool IsOn(FpsOption o, Dictionary<string, string> text) => o.Values.Length > 0 && Targets(o).All(t =>
        Line(t.Key).Matches(text[t.File]) is { Count: > 0 } m ? m.All(x => Norm(x.Value) == Norm(t.Value)) : t.File != _info);
    Dictionary<string, string> Texts() => new[] { _info, _video, _machine }.Where(File.Exists).ToDictionary(f => f, Read);
    public HashSet<string> On() { var t = Texts(); Revert(t, Log.Where(c => c.Id == Glow)); return All.Where(o => IsOn(o, t)).Select(o => o.Id).ToHashSet(); }

    /// <summary>Turns on exactly these options, on top of what the files had before this app changed them.</summary>
    public int Apply(ICollection<string> ids, bool glow)
    {
        var text = Texts(); var before = new Dictionary<string, string>(text);
        Revert(text, Log);
        var log = new List<Change>();
        foreach (var o in All.Where(o => ids.Contains(o.Id) && !IsOn(o, text))) Set(o, text, log);
        if (glow) Set(Bloom, text, log);
        Write(text, before, log);
        return log.Select(c => c.Id).Where(i => i != Glow).Distinct().Count();
    }

    /// <summary>Turns bloom on or puts it back, and leaves every other setting alone.</summary>
    public void SetGlow(bool on)
    {
        var text = Texts(); var before = new Dictionary<string, string>(text); var log = Log;
        Revert(text, log.Where(c => c.Id == Glow)); log.RemoveAll(c => c.Id == Glow);
        if (on) Set(Bloom, text, log);
        Write(text, before, log);
    }

    void Set(FpsOption o, Dictionary<string, string> text, List<Change> log)
    {
        foreach (var (file, key, value) in Targets(o))
        {
            var m = Line(key).Matches(text[file]);
            // Bloom is on unless a line turns it off, so no lines are added for it.
            if (m.Count == 0 && (file != _info || o.Id == Glow) || m.Count > 0 && m.All(x => Norm(x.Value) == Norm(value))) continue;
            log.Add(new(o.Id, file, key, value, m.Select(x => x.Value).ToArray()));
            text[file] = m.Count > 0 ? Line(key).Replace(text[file], value) : Insert(text[file], key, value);
        }
    }

    void Write(Dictionary<string, string> text, Dictionary<string, string> before, List<Change> log)
    {
        // The undo log goes first: if a write fails half way, undo still knows about every change.
        if (log.Count > 0) { Directory.CreateDirectory(Path.GetDirectoryName(_undo)!); File.WriteAllText(_undo + ".new", JsonSerializer.Serialize(log)); File.Move(_undo + ".new", _undo, true); }
        foreach (var (f, t) in text) if (t != before[f]) Save(f, t);
        if (log.Count == 0 && CanUndo) File.Delete(_undo);
    }

    // A value that something else changed since (a game update, a mod manager, the game's own menu) is left alone.
    void Revert(Dictionary<string, string> text, IEnumerable<Change> log)
    {
        foreach (var c in log.Reverse().Where(c => text.ContainsKey(c.File)))
        {
            var m = Line(c.Key).Matches(text[c.File]);
            if (c.Old.Length == 0) text[c.File] = new Regex($@"^[ \t]*""{Regex.Escape(c.Key)}""[ \t]+""{Regex.Escape(c.New)}""[ \t]*\r?\n", RegexOptions.Multiline).Replace(text[c.File], "", 1);
            else if (m.Count == c.Old.Length) { int i = 0; text[c.File] = Line(c.Key).Replace(text[c.File], x => { var old = c.Old[i++]; return x.Value == c.New ? old : x.Value; }); }
        }
    }

    static string Insert(string t, string key, string v)
    {
        var m = Regex.Match(t, @"^[ \t]*""?ConVars""?[^\r\n{]*\r?\n?[ \t]*\{[^\r\n]*(\r?\n)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success) throw new InvalidDataException("gameinfo.gi has no ConVars section.");
        return t.Insert(m.Index + m.Length, $"\t\t\"{key}\"\t\t\"{v}\"{m.Groups[1].Value}");
    }
}
