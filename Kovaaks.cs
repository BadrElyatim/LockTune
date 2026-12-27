using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HeroPainter;

public sealed record Reticle(string Kind, bool Exact, int DotSize, int DotBorder, int Width, int Height, int Gap, int LineBorder, Rgb Fill, Rgb Border);

/// <summary>What was read from KovaaK's. A null or empty part could not be read; Problems says why.</summary>
public sealed class KovaaksSettings
{
    public string Folder = "", SensScale = "";
    public double SensX, SensY;
    public double? Sens;
    public double YScale = 1;
    public string CrosshairFile = "";
    public Reticle? Crosshair;
    public string[] Body = Array.Empty<string>(), Head = Array.Empty<string>(), Kill = Array.Empty<string>();
    public List<string> Problems = new();
    public bool HasSounds => Body.Length + Head.Length + Kill.Length > 0;
}

public static class Kovaaks
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The FPSAimTrainer folder that holds the settings, or null when KovaaK's isn't installed (or was never run).</summary>
    public static string? Detect() => Painter.SteamLibraries()
        .Select(l => Path.GetFullPath(Path.Combine(l, "steamapps", "common", "FPSAimTrainer", "FPSAimTrainer")))
        .FirstOrDefault(d => File.Exists(Path.Combine(d, "Saved", "SaveGames", "PrimaryUserSettings.json")));

    static string Text(string file)
    {
        using var s = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(s, Encoding.UTF8, true);
        return r.ReadToEnd();
    }

    public static KovaaksSettings Read(string folder)
    {
        var k = new KovaaksSettings { Folder = folder };
        var save = Path.Combine(folder, "Saved", "SaveGames");
        var ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var l in Text(Path.Combine(save, "weaponsettings.ini")).Split('\n')) if (l.IndexOf('=') is > 0 and var i) ini[l[..i].Trim()] = l[(i + 1)..].Trim(); }
        catch (IOException) { k.Problems.Add("KovaaK's has no weapon settings saved yet, so there is no crosshair or hit sound to import."); }
        string Ini(string n) => ini.GetValueOrDefault(n, "");
        double Num(string n, double d) => double.TryParse(Ini(n), NumberStyles.Float, Inv, out var v) ? v : d;

        using var js = JsonDocument.Parse(Text(Path.Combine(save, "PrimaryUserSettings.json")));
        JsonElement? Get(string group, string id) => js.RootElement.TryGetProperty(group, out var g) && g.TryGetProperty(id, out var v) ? v : null;
        double F(string id, double d) => Get("floatSettings", "EFloatSettingId::" + id)?.GetDouble() ?? d;
        string S(string id) => Get("stringSettings", "EStringSettingId::" + id)?.GetString() ?? "";

        // Sensitivity: turn KovaaK's own scale into degrees per mouse count, then into Deadlock's.
        bool own = Ini("OverrideSens").Equals("true", StringComparison.OrdinalIgnoreCase);
        k.SensX = own ? Num("HorizontalSens", 0) : F("XSens", 0);
        k.SensY = own ? Num("VerticalSens", 0) : F("YSens", 0);
        k.SensScale = own && Ini("OverrideSensScaleString") != "" ? Ini("OverrideSensScaleString") : S("SensScaleString");
        try
        {
            var dpi = Get("integerSettings", "EIntegerSettingId::DPI")?.GetDouble() ?? 0;
            using var scales = JsonDocument.Parse(Text(Path.Combine(save, "FovSensConfig.json")));
            string? Formula(string name) => scales.RootElement.EnumerateArray().Where(x => x.GetProperty("ScaleName").GetString() == name)
                .Select(x => x.TryGetProperty("Sens", out var s) && s.TryGetProperty("IncrementFormula", out var f) ? f.GetString() : null).FirstOrDefault();
            double Turn(string f, double sens) => Formulas.Eval(f, new() { ["Sens"] = sens, ["DPI"] = dpi, ["FOV"] = F("FOV", 103), ["_pi"] = Math.PI });
            double unit = Turn(Formula("Deadlock") ?? "Sens * 0.044", 1);
            var from = Formula(k.SensScale) ?? throw new FormatException();
            double x = Turn(from, k.SensX) / unit, y = Turn(from, k.SensY) / unit;
            if (!(x > 0 && x < 100 && y > 0 && y < 100)) throw new FormatException();
            k.Sens = Math.Round(x, 5); k.YScale = Math.Round(y / x, 4);
        }
        catch (Exception ex) when (ex is FormatException or IOException or JsonException or KeyNotFoundException)
        { k.Problems.Add($"The sensitivity scale \"{k.SensScale}\" can't be converted."); }

        k.CrosshairFile = Path.GetFileName(Ini("CrosshairFile"));
        if (k.CrosshairFile != "")
            try
            {
                var m = Regex.Match(Ini("CrosshairColor"), @"X=([\d.]+)\s+Y=([\d.]+)\s+Z=([\d.]+)");
                double C(int i) => m.Success ? double.Parse(m.Groups[i].Value, Inv) : 1;
                k.Crosshair = Shape(Path.Combine(folder, "crosshairs", k.CrosshairFile), Num("CrosshairScale", 1), (C(1), C(2), C(3)));
                if (k.Crosshair == null) k.Problems.Add($"The crosshair {k.CrosshairFile} is empty.");
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or ArgumentException) { k.Problems.Add($"Couldn't open the crosshair {k.CrosshairFile}."); }

        string[] Sounds(string list, string what)
        {
            // KovaaK's keeps several sounds for one event as a list split by semicolons.
            var names = list.Split(';').Select(x => x.Trim()).Where(x => x != "" && x != "None").Distinct().ToArray();
            var found = names.Select(n => new[] { ".ogg", ".wav" }.Select(e => Path.Combine(folder, "sounds", Path.GetFileName(n) + e)).FirstOrDefault(File.Exists)).OfType<string>().ToArray();
            if (names.Length > 0 && found.Length == 0) k.Problems.Add($"The {what} sound {names[0]} isn't in KovaaK's sounds folder.");
            return found;
        }
        k.Body = Sounds(Ini("BodyHitSound"), "body hit"); k.Head = Sounds(Ini("HeadHitSound"), "head hit"); k.Kill = Sounds(S("KillConfirmedSound"), "kill");
        return k;
    }

    static byte Srgb(double v) { v = Math.Clamp(v, 0, 1); return (byte)Math.Round(255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055)); }
    static double Linear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);

    /// <summary>Measures a crosshair picture and describes it with what Deadlock can draw: a dot and four lines, with borders.</summary>
    public static Reticle? Shape(string file, double scale, (double R, double G, double B) tint)
    {
        var bmp = new BitmapImage();
        using (var s = File.OpenRead(file)) { bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = s; bmp.EndInit(); }
        var img = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = img.PixelWidth, h = img.PixelHeight;
        var px = new byte[w * h * 4]; img.CopyPixels(px, w * 4, 0);
        double A(int x, int y) => px[(y * w + x) * 4 + 3] / 255.0;
        double L(int x, int y) { int i = (y * w + x) * 4; return Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) / 255.0; }

        // Bright pixels are the coloured part and dark ones the border, unless the whole picture is dark.
        double maxL = 0, area = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { area += A(x, y); if (A(x, y) > 0.5) maxL = Math.Max(maxL, L(x, y)); }
        if (area < 0.5) return null;
        bool dark = maxL < 0.25;
        double Fill(int x, int y) => dark ? A(x, y) : A(x, y) * Math.Min(1, L(x, y) / maxL);
        double maxF = 0; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) maxF = Math.Max(maxF, Fill(x, y));
        double fill = 0, sum = 0, r = 0, g = 0, b = 0;
        int x0 = w, x1 = -1, y0 = h, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double f = Fill(x, y); fill += f;
                int i = (y * w + x) * 4;
                // The colour comes from the solid part only, because soft edges are darker.
                if (f >= 0.95 * maxF) { sum++; r += Linear(px[i + 2] / 255.0); g += Linear(px[i + 1] / 255.0); b += Linear(px[i] / 255.0); }
                if (f > 0.5) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            }
        if (x1 < 0 || sum == 0) return null;
        // Unreal stores the tint as linear light.
        var colour = new Rgb(Srgb(r / sum * tint.R), Srgb(g / sum * tint.G), Srgb(b / sum * tint.B));
        var black = new Rgb(0, 0, 0);
        int Px(double v, int min) => Math.Clamp((int)Math.Round(v * scale), min, 100);

        double cx = (x0 + x1) / 2.0, cy = (y0 + y1) / 2.0; int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        bool On(double x, double y) => x >= 0 && y >= 0 && x < w && y < h && Fill((int)x, (int)y) > 0.5;
        int mx = (int)cx, my = (int)cy;
        double solid = 0; for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (On(x, y)) solid++;

        double border = Math.Max(0, area - fill);
        if (On(mx, my) && Math.Abs(bw - bh) <= Math.Max(1, bw / 5) && solid / (bw * bh) > (bw <= 8 ? 0.5 : 0.6)) // tiny discs are blocky
        {
            // A disc or square: compare areas, which also counts soft edges correctly.
            double d = 2 * Math.Sqrt(fill / Math.PI), outer = 2 * Math.Sqrt(area / Math.PI);
            return new Reticle("dot", true, Px(d, 1), border / area < 0.1 ? 0 : Px((outer - d) / 2, 1), 2, 16, 4, 0, colour, black);
        }

        // Lines: thickness is measured near the outer end of each arm.
        int Across(bool vertical)
        {
            int n = 0;
            if (vertical) { int y = y0 + Math.Max(0, bh / 10); for (int x = x0; x <= x1; x++) if (On(x, y)) n++; }
            else { int x = x0 + Math.Max(0, bw / 10); for (int y = y0; y <= y1; y++) if (On(x, y)) n++; }
            return n;
        }
        int t = Math.Max(1, (Across(true) + Across(false) + 1) / 2);
        double band = t / 2.0 + 0.5, inside = 0;
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (On(x, y) && (Math.Abs(x - cx) <= band || Math.Abs(y - cy) <= band)) inside++;
        double half = (bw + bh) / 4.0;
        if (inside / solid > 0.9 && t < half)
        {
            // Walk out from the centre along the right arm: optional dot, then the gap, then the line.
            int run = 0, x = mx; while (x <= x1 && On(x, my)) { x++; run++; }
            int gapEnd = x; while (gapEnd <= x1 && !On(gapEnd, my)) gapEnd++;
            bool centre = run > 0, plus = centre && gapEnd > x1;
            double inner = plus ? 0 : gapEnd - cx - 0.5;
            int perim = (int)(border / Math.Max(1, solid) * t / 2 + 0.5);
            int lb = border / area < 0.1 ? 0 : Px(Math.Max(1, perim), 1);
            return new Reticle(plus ? "plus" : centre ? "cross with dot" : "cross", true, centre && !plus ? Px(2 * (x - cx - 0.5), 1) : 0, lb, Px(t, 1), Px(half - inner, 1), plus ? 0 : Px(inner, 0), lb, colour, black);
        }
        return new Reticle("dot", false, 4, border / area < 0.1 ? 0 : 1, 2, 16, 4, 0, colour, black);
    }

    /// <summary>Which sounds a pack holds and how loud, written into the pack so the app can tell whether it's still the same.</summary>
    public static string SoundText(KovaaksSettings k, double volume)
    {
        string L(string[] f) => string.Join(";", f.Select(Path.GetFileNameWithoutExtension));
        return $"sounds={L(k.Body)}|{L(k.Head)}|{L(k.Kill)}\nvolume={volume * 100:0}\n";
    }

    static float Peak(double volume) => (float)(0.8 * Math.Clamp(volume, 0, 1)); // Deadlock's own hit sounds peak at about 0.8
    public static byte[] Preview(string file, double volume) => Pcm.Load(file, 3).Loud().ToWav(Peak(volume));

    /// <summary>Writes the hit sounds as their own small pack, separate from the hero colours.</summary>
    public static BuildResult ApplySounds(string addons, KovaaksSettings k, double volume)
    {
        var files = new List<(string, byte[])>();
        // Deadlock plays a body hit twice: a quiet "send" tick and the much louder "receive" sound at the enemy. The headshot
        // event reads the "send_crit" files for both. The receive event is 6.5 dB below the headshot one, so its files are made louder.
        foreach (var (kinds, src) in new[] { ("send_default send_shield_default", k.Body), ("receive_default", k.Body), ("send_crit", k.Head), ("send_lethal", k.Kill) })
        {
            if (src.Length == 0) continue;
            bool receive = kinds == "receive_default";
            var data = src.Select(f => Pcm.Load(f, 3).Loud(receive ? 0.32 : 0.21).ToVsnd(Peak(volume) * (receive ? 1.2f : 1))).ToArray();
            foreach (var kind in kinds.Split(' '))
                for (int i = 0; i < 6; i++) files.Add(($"sounds/hit_indicators/damage_{kind}_{i + 1:00}.vsnd_c", data[i % data.Length]));
        }
        if (files.Count == 0) throw new InvalidDataException("KovaaK's has no hit sounds set.");
        files.Add((Painter.SoundMarker, Encoding.UTF8.GetBytes("Made with LockTune\n" + SoundText(k, volume))));
        return Painter.Install(addons, Painter.SoundMarker, tmp => { Vpk.Write(tmp, files); return (files.Count - 1, 0, files.Select(x => x.Item1).ToHashSet()); });
    }
}

/// <summary>Evaluates the small formulas in KovaaK's FovSensConfig.json: + - * / ^ ( ) numbers and names.</summary>
public static class Formulas
{
    public static double Eval(string f, Dictionary<string, double> vars)
    {
        var t = Regex.Matches(f, @"[\d.]+|[A-Za-z_]\w*|\S").Select(m => m.Value).ToArray(); int p = 0;
        bool Take(string s) { if (p < t.Length && t[p] == s) { p++; return true; } return false; }
        double Sum() { double v = Product(); while (true) if (Take("+")) v += Product(); else if (Take("-")) v -= Product(); else return v; }
        double Product() { double v = Pow(); while (true) if (Take("*")) v *= Pow(); else if (Take("/")) v /= Pow(); else return v; }
        double Pow() { double v = Atom(); return Take("^") ? Math.Pow(v, Pow()) : v; }
        double Atom()
        {
            if (Take("-")) return -Atom();
            if (Take("(")) { double v = Sum(); return Take(")") ? v : throw new FormatException(); }
            if (p >= t.Length) throw new FormatException();
            var s = t[p++];
            return vars.TryGetValue(s, out var x) ? x : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out x) ? x : throw new FormatException();
        }
        double r = Sum();
        return p == t.Length ? r : throw new FormatException();
    }
}

/// <summary>Deadlock's own settings files. Only the named values are changed, and the old ones are kept for undo.</summary>
public sealed class DeadlockSettings
{
    public sealed record Change(string File, string Key, string Old);
    readonly string? _user, _citadel; readonly string _undo;

    public DeadlockSettings(string? userDir, string? addons, string dataDir)
    { _user = userDir; _citadel = addons == null ? null : Path.GetDirectoryName(addons); _undo = Path.Combine(dataDir, "kovaaks_undo.json"); }

    /// <summary>The settings folder of the Steam account that played Deadlock last on this PC.</summary>
    public static string? DetectUser()
    {
        if (Painter.SteamLibraries().FirstOrDefault() is not string steam || !Directory.Exists(Path.Combine(steam, "userdata"))) return null;
        return Directory.EnumerateDirectories(Path.Combine(steam, "userdata")).Select(d => Path.Combine(d, "1422450"))
            .Where(d => File.Exists(Path.Combine(d, "local", "cfg", "user_convars_0_slot0.vcfg")))
            .MaxBy(d => File.GetLastWriteTimeUtc(Path.Combine(d, "local", "cfg", "user_convars_0_slot0.vcfg")));
    }

    public bool CanUndo => File.Exists(_undo);
    IEnumerable<string> HeroFiles => new[] { _user == null ? null : Path.Combine(_user, "remote", "cfg", "citadel_hero_settings.lst"), _citadel == null ? null : Path.Combine(_citadel, "cfg", "citadel_hero_settings.lst") }.OfType<string>().Where(File.Exists);
    string? Convars => _user == null ? null : Path.Combine(_user, "local", "cfg", "user_convars_0_slot0.vcfg");
    public bool Found => HeroFiles.Any();

    internal static Regex Find(string file, string key) => file.EndsWith(".lst")
        ? new Regex($@"(?<=^\s*base\s*=[^}}]*?^[ \t]*{Regex.Escape(key)}[ \t]*=[ \t]*"")[^""]*", RegexOptions.Multiline)
        : new Regex($@"(?<=^[ \t]*""{Regex.Escape(key)}""[ \t]+"")[^""]*", RegexOptions.Multiline);

    // Latin-1 keeps every byte of the file as it was.
    internal static List<Change> Write(string file, IEnumerable<(string Key, string Value)> values)
    {
        var text = Text(file); var old = new List<Change>(); var start = text;
        foreach (var (key, value) in values)
        {
            var m = Find(file, key).Match(text);
            if (!m.Success || m.Value == value) continue;
            old.Add(new Change(file, key, m.Value));
            text = text[..m.Index] + value + text[(m.Index + m.Length)..];
        }
        if (text == start) return old;
        File.WriteAllText(file + ".new", text, Encoding.Latin1);
        File.Move(file + ".new", file, true);
        return old;
    }

    static (List<(string Key, string Value)> Hero, List<(string Key, string Value)> Cvar) Values(KovaaksSettings k, bool sens, bool crosshair)
    {
        string N(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        var hero = new List<(string, string)>(); var cvar = new List<(string, string)>();
        if (sens && k.Sens is double s)
        {
            hero.Add(("mouse_sensitivity", N(s))); hero.Add(("mouse_sensitivity_y_scale", N(k.YScale)));
            cvar.Add(("sensitivity", N(s))); cvar.Add(("sensitivity_y_scale", N(k.YScale)));
        }
        if (crosshair && k.Crosshair is { } c)
        {
            bool lines = c.Kind != "dot", dot = c.DotSize > 0;
            void H(string n, object v) => hero.Add(("crosshair_" + n, $"{v}"));
            H("themed", "false");
            H("pip_opacity", lines ? 1 : 0); H("pip_outline_opacity", lines && c.LineBorder > 0 ? 1 : 0);
            H("dot_opacity", dot ? 1 : 0); H("dot_outline_opacity", dot && c.DotBorder > 0 ? 1 : 0);
            if (dot) { H("dot_size", c.DotSize); H("dot_outline_gap", 0); if (c.DotBorder > 0) H("dot_outline_border", c.DotBorder); }
            if (lines)
            {
                H("pip_width", c.Width); H("pip_height", c.Height); H("pip_gap", c.Gap); H("pip_gap_static", "true"); H("pip_gap_collapse", "true");
                H("pip_outline_gap", 0); if (c.LineBorder > 0) H("pip_outline_border", c.LineBorder);
            }
            H("color_r", c.Fill.R); H("color_g", c.Fill.G); H("color_b", c.Fill.B);
            H("outline_color_r", c.Border.R); H("outline_color_g", c.Border.G); H("outline_color_b", c.Border.B);
        }
        return (hero, cvar);
    }

    static string Text(string file) => File.ReadAllText(file, Encoding.Latin1);

    /// <summary>True when an import would change nothing. A value that a file doesn't have can't be written either, so it doesn't count.</summary>
    public bool Same(KovaaksSettings k, bool sens, bool crosshair)
    {
        var (hero, cvar) = Values(k, sens, crosshair);
        bool Ok(string file, List<(string Key, string Value)> v) { var t = Text(file); return v.All(x => Find(file, x.Key).Match(t) is var m && (!m.Success || m.Value == x.Value)); }
        return HeroFiles.All(f => Ok(f, hero)) && (cvar.Count == 0 || !File.Exists(Convars) || Ok(Convars!, cvar));
    }

    /// <summary>The sensitivity and crosshair that are set in Deadlock now. Null when they can't be read, or when each hero has its own crosshair colours.</summary>
    public (double? Sens, Reticle? Crosshair) Now()
    {
        if (HeroFiles.FirstOrDefault() is not string file) return (null, null);
        var t = Text(file);
        string S(string key) => Find(file, key).Match(t).Value;
        double N(string key, double d = 0) => double.TryParse(S(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : d;
        int I(string key) => (int)Math.Clamp(Math.Round(N("crosshair_" + key)), 0, 255);
        double? sens = N("mouse_sensitivity") is > 0 and var x ? x : null;
        bool lines = N("crosshair_pip_opacity") > 0, dot = N("crosshair_dot_opacity") > 0;
        if (S("crosshair_themed") != "false" || !lines && !dot) return (sens, null);
        return (sens, new Reticle(lines ? "cross" : "dot", true, dot ? I("dot_size") : 0, N("crosshair_dot_outline_opacity") > 0 ? I("dot_outline_border") : 0, I("pip_width"), I("pip_height"), I("pip_gap"),
            N("crosshair_pip_outline_opacity") > 0 ? I("pip_outline_border") : 0, new Rgb((byte)I("color_r"), (byte)I("color_g"), (byte)I("color_b")), new Rgb((byte)I("outline_color_r"), (byte)I("outline_color_g"), (byte)I("outline_color_b"))));
    }

    /// <summary>Returns how many values changed. The first import's old values are kept, so undo goes back to before any import.</summary>
    public int Import(KovaaksSettings k, bool sens, bool crosshair)
    {
        var (hero, cvar) = Values(k, sens, crosshair);
        var log = Log(); int n = 0;
        void Do(string file, List<(string, string)> v)
        {
            var done = Write(file, v); n += done.Count;
            log.AddRange(done.Where(d => !log.Any(o => o.File == d.File && o.Key == d.Key)));
            if (done.Count > 0) { Directory.CreateDirectory(Path.GetDirectoryName(_undo)!); File.WriteAllText(_undo, JsonSerializer.Serialize(log)); }
        }
        foreach (var f in HeroFiles) Do(f, hero);
        if (cvar.Count > 0 && File.Exists(Convars)) Do(Convars!, cvar);
        return n;
    }

    List<Change> Log() => CanUndo ? JsonSerializer.Deserialize<List<Change>>(File.ReadAllText(_undo)) ?? new() : new();
    static bool IsCross(Change c) => c.Key.StartsWith("crosshair_");

    /// <summary>The parts that an import changed, so there is something to put back.</summary>
    public (bool Sens, bool Cross) Mine { get { var log = Log(); return (log.Any(x => !IsCross(x)), log.Any(IsCross)); } }

    /// <summary>Puts back what was there before the first import: both parts, or only one of them.</summary>
    public int Undo(bool sens = true, bool crosshair = true)
    {
        if (!CanUndo) return 0;
        int n = 0; var log = Log(); var back = log.Where(x => IsCross(x) ? crosshair : sens).ToList();
        foreach (var g in back.GroupBy(x => x.File))
            if (File.Exists(g.Key)) n += Write(g.Key, g.Select(x => (x.Key, x.Old))).Count;
        if (back.Count == log.Count) File.Delete(_undo); else File.WriteAllText(_undo, JsonSerializer.Serialize(log.Except(back)));
        return n;
    }
}
