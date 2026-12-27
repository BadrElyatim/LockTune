using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HeroPainter;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    public static bool TryParse(string? s, out Rgb c)
    {
        c = default;
        s = (s ?? "").Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(x => $"{x}{x}"));
        if (!Regex.IsMatch(s, "^[0-9a-fA-F]{6}$")) return false;
        c = new Rgb(Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..], 16));
        return true;
    }
}

public sealed record VpkEntry(string Path, ushort Archive, uint Offset, uint Length, byte[] Preload);

/// <summary>Minimal reader/writer for Valve VPK archives (v1/v2 read, single-file v2 write).</summary>
public static class Vpk
{
    public static List<VpkEntry> ReadTree(Stream s, out long dataStart)
    {
        var r = new BinaryReader(s, Encoding.UTF8, true);
        if (r.ReadUInt32() != 0x55AA1234) throw new InvalidDataException("Not a VPK file.");
        uint ver = r.ReadUInt32(), tree = r.ReadUInt32();
        if (ver == 2) r.ReadBytes(16);
        dataStart = s.Position + tree;
        var blob = r.ReadBytes((int)tree);
        int p = 0;
        string Str() { int a = p; while (blob[p] != 0) p++; return Encoding.UTF8.GetString(blob, a, p++ - a); }
        var list = new List<VpkEntry>();
        for (string ext; (ext = Str()) != "";)
            for (string dir; (dir = Str()) != "";)
                for (string name; (name = Str()) != "";)
                {
                    ushort pre = BitConverter.ToUInt16(blob, p + 4), arc = BitConverter.ToUInt16(blob, p + 6);
                    uint off = BitConverter.ToUInt32(blob, p + 8), len = BitConverter.ToUInt32(blob, p + 12);
                    p += 18;
                    list.Add(new VpkEntry((dir == " " ? "" : dir + "/") + name + (ext == " " ? "" : "." + ext), arc, off, len, blob[p..(p + pre)]));
                    p += pre;
                }
        return list;
    }

    public static byte[] ReadFile(Stream s, long dataStart, VpkEntry e)
    {
        if (e.Archive != 0x7FFF) throw new NotSupportedException("Multi-part VPK.");
        var b = new byte[e.Preload.Length + e.Length];
        e.Preload.CopyTo(b, 0);
        s.Position = dataStart + e.Offset;
        s.ReadExactly(b, e.Preload.Length, (int)e.Length);
        return b;
    }

    /// <summary>Reads one file from Deadlock's own archives (citadel/pak01).</summary>
    public static byte[] FromGame(string citadel, string path) =>
        FromGame(citadel, new HashSet<string> { path }).GetValueOrDefault(path) ?? throw new InvalidDataException("Deadlock no longer has " + path + ".");

    /// <summary>Reads several files in one go. Files the game doesn't have are left out.</summary>
    public static Dictionary<string, byte[]> FromGame(string citadel, HashSet<string> paths)
    {
        using var s = File.Open(Path.Combine(citadel, "pak01_dir.vpk"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var found = new Dictionary<string, byte[]>();
        foreach (var e in ReadTree(s, out long start).Where(x => paths.Contains(x.Path)))
        {
            if (e.Archive == 0x7FFF) { found[e.Path] = ReadFile(s, start, e); continue; }
            using var p = File.Open(Path.Combine(citadel, $"pak01_{e.Archive:000}.vpk"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            found[e.Path] = ReadFile(p, 0, e with { Archive = 0x7FFF });
        }
        return found;
    }

    public static void Write(string path, IEnumerable<(string Path, byte[] Data)> files)
    {
        var data = new MemoryStream();
        var seen = new Dictionary<string, uint>();
        var tree = new MemoryStream();
        var w = new BinaryWriter(tree);
        void Str(string s) { w.Write(Encoding.UTF8.GetBytes(s)); w.Write((byte)0); }
        var parts = files.Select(f =>
        {
            int slash = f.Path.LastIndexOf('/'), dot = f.Path.LastIndexOf('.');
            return (Ext: f.Path[(dot + 1)..], Dir: slash < 0 ? " " : f.Path[..slash], Name: f.Path[(slash + 1)..dot], f.Data);
        });
        foreach (var ext in parts.GroupBy(x => x.Ext).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Str(ext.Key);
            foreach (var dir in ext.GroupBy(x => x.Dir).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                Str(dir.Key);
                foreach (var f in dir.OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    var key = Convert.ToHexString(SHA1.HashData(f.Data));
                    if (!seen.TryGetValue(key, out uint off)) { off = (uint)data.Length; seen[key] = off; data.Write(f.Data); }
                    Str(f.Name);
                    w.Write(Crc32(f.Data)); w.Write((ushort)0); w.Write((ushort)0x7FFF);
                    w.Write(off); w.Write((uint)f.Data.Length); w.Write((ushort)0xFFFF);
                }
                w.Write((byte)0);
            }
            w.Write((byte)0);
        }
        w.Write((byte)0);
        using var o = new BinaryWriter(File.Create(path));
        o.Write(0x55AA1234u); o.Write(2u); o.Write((uint)tree.Length); o.Write((uint)data.Length);
        o.Write(0u); o.Write(0u); o.Write(0u);
        o.Write(tree.GetBuffer(), 0, (int)tree.Length);
        o.Write(data.GetBuffer(), 0, (int)data.Length);
    }

    static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    static uint Crc32(byte[] d) { uint c = ~0u; foreach (var b in d) c = Table[(c ^ b) & 255] ^ (c >> 8); return ~c; }
}

public static class Heroes
{
    public const string Other = "Items & other";
    // Current and older model folders, matched to names from the game's own hero list.
    static readonly (string Name, string Folders)[] Map =
    {
        ("Abrams", "abrams atlas_detective atlas_detective_v2"), ("Apollo", "fencer"), ("Baba", "baba"), ("Bebop", "bebop"),
        ("Billy", "punkgoat"), ("Calico", "nano"), ("Celeste", "unicorn"), ("Deadman Danny", "deadpack"), ("Drifter", "drifter"),
        ("Dynamo", "dynamo prof_dynamo"), ("Graves", "necro"), ("Grey Talon", "archer archer_v2 grey_talon"), ("Haze", "haze haze_v2"),
        ("Holliday", "astro"), ("Infernus", "inferno inferno_v4"), ("Ivy", "ivy tengu"), ("Kelvin", "kelvin kelvin_v2 kelvin_explorer"),
        ("Lady Geist", "geist ghost"), ("Lash", "lash lash_v2"), ("McGinnis", "mcginnis engineer"), ("Mina", "vampirebat"),
        ("Mirage", "mirage mirage_v2"), ("Mo & Krill", "digger"), ("Nurse Harrow", "nurse"), ("Paige", "bookworm"), ("Paradox", "chrono"),
        ("Pocket", "pocket synth"), ("Rat King", "ratking"), ("Raven", "operative"), ("Rem", "familiar"), ("Seven", "gigawatt gigawatt_prisoner"),
        ("Shiv", "shiv shiv_ult"), ("Silver", "werewolf"), ("Sinclair", "magician magician_v2"), ("Solomon", "chessmaster"),
        ("The Doorman", "doorman doorman_v2"), ("Venator", "priest"), ("Victor", "frank frank_v2"), ("Vindicta", "hornet_v3 vindicta"),
        ("Violet", "artist"), ("Viscous", "viscous"), ("Vyper", "viper"), ("Warden", "warden"),
        ("Wraith", "wraith wraith_gen_man wraith_magician wraith_puppeteer"), ("Yamato", "yamato yamato_v2"),
    };
    static readonly (string Key, string Name)[] Outfits =
    {
        ("abrams", "Abrams"), ("bebop", "Bebop"), ("chrono", "Paradox"), ("haze", "Haze"), ("_ghost_", "Lady Geist"), ("_gig_", "Seven"),
        ("ivy", "Ivy"), ("kelvin", "Kelvin"), ("mirage", "Mirage"), ("pocket", "Pocket"), ("shiv", "Shiv"), ("vindicta", "Vindicta"),
        ("warden", "Warden"), ("wraith", "Wraith"),
    };
    static readonly Dictionary<string, string> ByFolder =
        Map.SelectMany(m => m.Folders.Split(' ').Select(f => (f, m.Name))).ToDictionary(x => x.f, x => x.Name);
    public static readonly string[] All = Map.Select(m => m.Name).Append(Other).ToArray();
    public static string Of(string path)
    {
        var p = path.Split('/');
        // Christmas outfits share one folder, so those are matched by file name.
        if (p.Length > 3 && p[2] == "items")
            return Outfits.FirstOrDefault(o => p[^1].Contains(o.Key)).Name ?? Other;
        return p.Length > 2 && ByFolder.TryGetValue(p[2], out var n) ? n : Other;
    }
}

/// <param name="Glow">Made by 2.4, which also turned on the game's bloom.</param>
/// <param name="Text">Everything the pack says about itself, one "name=value" per line.</param>
public sealed record PackInfo(string File, string Colour, bool Glow, bool Flat, string Text)
{
    /// <summary>The heroes that have their own colour in this pack.</summary>
    public Dictionary<string, Rgb> Heroes { get; } = Regex.Matches(Text, "^([^=\n]+)=(#[0-9A-F]{6})$", RegexOptions.Multiline).Where(m => m.Groups[1].Value != "colour")
        .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => Rgb.TryParse(g.First().Groups[2].Value, out var c) ? c : default);
}
public sealed record BuildResult(string File, int Files, int Coloured, List<string> Overrides);

public static class Painter
{
    public const string Marker = "hero_painter.txt", SoundMarker = "hero_painter_sounds.txt";
    // A flat BC7 (mode 5) block: this is the solid green every colour texture in the template holds.
    static readonly byte[] Green = Convert.FromHexString("2000C0FF0F000000ACAAAAAA00000000");

    public static byte[] ColourBlock(Rgb c)
    {
        var b = (byte[])Green.Clone();
        int bit = 8; // after the mode and rotation bits: R0 R1 G0 G1 B0 B1, 7 bits each
        foreach (byte v in new[] { c.R, c.R, c.G, c.G, c.B, c.B })
        {
            int q = (v * 127 + 127) / 255;
            for (int i = 0; i < 7; i++, bit++)
                b[bit >> 3] = (byte)((b[bit >> 3] & ~(1 << (bit & 7))) | (((q >> i) & 1) << (bit & 7)));
        }
        return b;
    }

    static float Linear(byte v) { double s = v / 255.0; return (float)(s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4)); }

    /// <summary>Recolours one compiled texture in place. Returns false if it is not a colour texture.</summary>
    static bool Recolour(byte[] f, Rgb c)
    {
        int size = (int)BitConverter.ToUInt32(f, 0);
        if (f.Length != size + 16 || !f.AsSpan(size).SequenceEqual(Green)) return false;
        ColourBlock(c).CopyTo(f, size);
        int p = 8 + (int)BitConverter.ToUInt32(f, 8), n = (int)BitConverter.ToUInt32(f, 12);
        for (int i = 0; i < n; i++, p += 12)
            if (Encoding.ASCII.GetString(f, p, 4) == "DATA")
            {
                int d = p + 4 + (int)BitConverter.ToUInt32(f, p + 4) + 4; // average colour, after version and flags
                BitConverter.GetBytes(Linear(c.R)).CopyTo(f, d);
                BitConverter.GetBytes(Linear(c.G)).CopyTo(f, d + 4);
                BitConverter.GetBytes(Linear(c.B)).CopyTo(f, d + 8);
            }
        return true;
    }

    /// <summary>
    /// KovaaK's look: one solid colour without light or shadow on it. The texture goes nearly black, so the game's lights
    /// have nothing to light up, and the material's own light is raised to make up for it. Nothing gets brighter than the
    /// colour itself, so there is no halo.
    /// </summary>
    const float FlatLight = 0.05f;
    static Rgb Dim(Rgb c)
    {
        // Grey, so the hue comes from the material's own light alone: a small part of a colour would be rounded away in a dark texture.
        double x = Linear(Math.Max(c.R, Math.Max(c.G, c.B))) * FlatLight;
        byte v = x == 0 ? (byte)0 : Math.Max((byte)10, (byte)Math.Round(255 * (x <= 0.0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055)));
        v = (byte)Math.Round((v * 127 + 127) / 255 * 255 / 127.0); // as exact as the texture can store it
        return new(v, v, v);
    }

    /// <summary>
    /// The glow and outline colours sit in the material itself, not in a texture. The game multiplies the glow by the
    /// texture colour, by the material's own factor (0 = not at all, 1 = fully and when the material doesn't say), so that is divided out again to keep the hue.
    /// </summary>
    static void Tint(byte[] f, Rgb c, bool flat, (int Glow, int Outline, float Factor, int Strength) at)
    {
        float[] lin = { Linear(c.R), Linear(c.G), Linear(c.B) };
        var tex = flat ? Dim(c) : c; float[] seen = { Linear(tex.R), Linear(tex.G), Linear(tex.B) };
        var t = lin.Select((x, i) => x == 0 ? 0 : x / (1 + (seen[i] - 1) * at.Factor)).ToArray();
        float k = t.Max() > 0 ? lin.Max() / t.Max() : 0; // never brighter than the colour itself
        double need = flat && k > 0 ? 1.0 / k : 1, strength = Math.Min(need, 10); // the game stops at 10, so the colour carries the rest
        BitConverter.GetBytes(strength).CopyTo(f, at.Strength);
        for (int i = 0; i < 3; i++)
        {
            double x = t[i] * k * (need / strength), s = x <= 0.0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055;
            BitConverter.GetBytes(x == 0 ? 0.0 : Math.Min(need / strength > 1 ? 9 : 1, Math.Round(s, 6))).CopyTo(f, at.Glow + i * 8);
            BitConverter.GetBytes((i == 0 ? c.R : i == 1 ? c.G : c.B) / 255.0).CopyTo(f, at.Outline + i * 8);
        }
    }

    static MemoryStream Template(out Dictionary<string, (int Glow, int Outline, float Factor, int Strength)> tints)
    {
        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("template.zip")!;
        using var zip = new ZipArchive(res);
        using (var r = new StreamReader(zip.GetEntry("glow.txt")!.Open()))
            tints = r.ReadToEnd().Split('\n').Select(l => l.Split('|')).ToDictionary(x => x[0],
                x => (int.Parse(x[1]), int.Parse(x[2]), float.Parse(x[3], System.Globalization.CultureInfo.InvariantCulture), int.Parse(x[4])));
        using var e = zip.GetEntry("template.vpk")!.Open();
        var ms = new MemoryStream(); e.CopyTo(ms); ms.Position = 0;
        return ms;
    }

    public static (int Files, int Coloured, HashSet<string> Paths) Build(string file, Rgb colour, IReadOnlyDictionary<string, Rgb> perHero, bool flat = false)
    {
        using var t = Template(out var tints);
        var tree = Vpk.ReadTree(t, out long start);
        int coloured = 0;
        var files = new List<(string, byte[])>(tree.Count + 1);
        foreach (var e in tree)
        {
            var d = Vpk.ReadFile(t, start, e);
            var c = perHero.TryGetValue(Heroes.Of(e.Path), out var h) ? h : colour;
            if (e.Path.EndsWith(".vtex_c") && Recolour(d, flat ? Dim(c) : c)) coloured++;
            if (tints.TryGetValue(e.Path, out var at)) Tint(d, c, flat, at);
            files.Add((e.Path, d));
        }
        files.Add((Marker, Encoding.UTF8.GetBytes("Made with Hero Painter\ncolour=" + colour.Hex + (flat ? "\nlook=kovaaks" : "") + "\n" +
            string.Concat(perHero.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value.Hex}\n")))));
        Vpk.Write(file, files);
        return (tree.Count, coloured, tree.Select(x => x.Path).ToHashSet());
    }

    static IEnumerable<(int Slot, string File)> Packs(string addons) =>
        Directory.EnumerateFiles(addons, "pak*_dir.vpk")
            .Select(f => (M: Regex.Match(Path.GetFileName(f), @"^pak(\d{2})_dir\.vpk$", RegexOptions.IgnoreCase), f))
            .Where(x => x.M.Success).Select(x => (int.Parse(x.M.Groups[1].Value), x.f)).OrderBy(x => x.Item1);

    /// <summary>Every file that the active mods change, except those in one pack.</summary>
    public static HashSet<string> ActiveFiles(string addons, string? except)
    {
        var all = new HashSet<string>();
        foreach (var (_, f) in Packs(addons).Where(x => x.File != except))
            try { using var s = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); all.UnionWith(Vpk.ReadTree(s, out _).Select(e => e.Path)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException) { }
        return all;
    }

    /// <summary>A file as the game sees it: from the first active mod that has it, otherwise from the game.</summary>
    public static byte[] ReadActive(string addons, string path)
    {
        foreach (var (_, f) in Packs(addons))
            try
            {
                using var s = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (Vpk.ReadTree(s, out long st).FirstOrDefault(e => e.Path == path) is { } m) return Vpk.ReadFile(s, st, m);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException or NotSupportedException) { }
        return Vpk.FromGame(Path.GetDirectoryName(addons)!, path);
    }

    /// <summary>Finds our pack by the marker inside it, so it is still found if a mod manager renames it.</summary>
    public static PackInfo? FindOurs(string addons, string marker = Marker)
    {
        foreach (var (_, f) in Packs(addons))
            try
            {
                using var s = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var m = Vpk.ReadTree(s, out long st).FirstOrDefault(e => e.Path == marker);
                if (m == null) continue;
                var txt = Encoding.UTF8.GetString(Vpk.ReadFile(s, st, m));
                return new PackInfo(f, Regex.Match(txt, "colour=(#[0-9A-F]{6})").Groups[1].Value, Regex.IsMatch(txt, @"^glow=(?!1\s)\d", RegexOptions.Multiline), txt.Contains("\nlook=kovaaks\n"), txt);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException or ArgumentException) { }
        return null;
    }

    public static BuildResult Apply(string addons, Rgb colour, IReadOnlyDictionary<string, Rgb> perHero, bool flat = false) =>
        Install(addons, Marker, tmp => Build(tmp, colour, perHero, flat));

    /// <summary>Writes a pack over our earlier one with the same marker, or into the lowest free slot.</summary>
    public static BuildResult Install(string addons, string marker, Func<string, (int Files, int Coloured, HashSet<string> Paths)> build)
    {
        var ours = FindOurs(addons, marker)?.File;
        var used = Packs(addons).Select(x => x.Slot).ToHashSet();
        int slot = ours != null ? int.Parse(Path.GetFileName(ours).Substring(3, 2)) : Enumerable.Range(1, 99).FirstOrDefault(i => !used.Contains(i));
        if (slot == 0) throw new IOException("All 99 pak slots are in use. Remove a mod first.");
        var target = ours ?? Path.Combine(addons, $"pak{slot:00}_dir.vpk");
        var tmp = target + ".new";
        try
        {
            var (files, coloured, paths) = build(tmp);
            File.Move(tmp, target, true);
            var over = new List<string>();
            foreach (var (s, f) in Packs(addons).Where(x => x.Slot < slot))
                try
                {
                    using var st = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (Vpk.ReadTree(st, out _).Any(e => paths.Contains(e.Path))) over.Add(Path.GetFileName(f));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException) { }
            return new BuildResult(target, files, coloured, over);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    /// <summary>Steam's own folder first, then every library folder.</summary>
    public static List<string> SteamLibraries()
    {
        var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam == null) return new();
        var libs = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            libs.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
        return libs;
    }

    public static string? DetectAddons()
    {
        foreach (var l in SteamLibraries())
        {
            var citadel = Path.GetFullPath(Path.Combine(l, "steamapps", "common", "Deadlock", "game", "citadel"));
            if (Directory.Exists(citadel)) return Path.Combine(citadel, "addons");
        }
        return null;
    }

    /// <summary>The game only reads the addons folder if gameinfo.gi lists it as a search path.</summary>
    public static bool? ModsEnabled(string addons)
    {
        var gi = Path.Combine(Path.GetDirectoryName(addons) ?? "", "gameinfo.gi");
        return File.Exists(gi) ? Regex.IsMatch(File.ReadAllText(gi), @"^\s*Game\s+""?citadel/addons""?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase) : null;
    }
}
