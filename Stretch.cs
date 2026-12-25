using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HeroPainter;

/// <summary>Changes the main screen's resolution for as long as the game runs. Windows itself never saves the change.</summary>
public static class Display
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public short Spec, Driver, Size, Extra; public int Fields, X, Y, Orientation, FixedOutput;
        public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels; public int Bpp, W, H, Flags, Hz, A, B, C, D, E, F, G, I;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? dev, int i, ref DevMode m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DevMode m, IntPtr h, int flags, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, IntPtr m, IntPtr h, int flags, IntPtr p);

    static string Main => System.Windows.Forms.Screen.PrimaryScreen!.DeviceName;
    static DevMode New() => new() { Size = (short)Marshal.SizeOf<DevMode>() };
    // -2 is the resolution saved in Windows, so this stays right while a stretched one is in use.
    public static (int W, int H, int Hz) Native { get { var m = New(); return EnumDisplaySettings(Main, -2, ref m) ? (m.W, m.H, m.Hz) : (1920, 1080, 60); } }

    /// <summary>Narrower resolutions with the screen's own height, widest first.</summary>
    public static List<(int W, int H)> Narrow()
    {
        var n = Native; var l = new HashSet<(int, int)>(); var m = New();
        for (int i = 0; EnumDisplaySettings(Main, i, ref m); i++) if (m.H == n.H && m.W < n.W && m.W >= n.W * 0.6 && m.Hz >= n.Hz) l.Add((m.W, m.H));
        return l.OrderByDescending(x => x.Item1).ToList();
    }

    public static bool Set(int w, int h, bool test = false)
    {
        var m = New(); m.W = w; m.H = h; m.Hz = Native.Hz; m.FixedOutput = 1; // 1 = fill the screen
        m.Fields = 0x80000 | 0x100000 | 0x400000 | 0x20000000;
        if (ChangeDisplaySettingsEx(Main, ref m, IntPtr.Zero, 2, IntPtr.Zero) != 0) m.Fields &= ~0x20000000;
        return ChangeDisplaySettingsEx(Main, ref m, IntPtr.Zero, test ? 2 : 4, IntPtr.Zero) == 0;
    }
    public static void Restore() => ChangeDisplaySettingsEx(Main, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
}

/// <summary>A small pack that squeezes the HUD sideways by as much as the screen stretches it.</summary>
public static class HudFix
{
    public const string Marker = "hero_painter_hud.txt";
    // The game's hud.vxml loads all of these. The first one that no other mod changes is used, so HUD mods keep working.
    static readonly string[] Styles = { "npc_icons", "ability_property_icons", "hud_common" };

    // Menus and tooltips that the game places at the mouse are left out, so they stay where they belong.
    static readonly string[] Parts = { ".HudCore", "#HudExperimentsContainer", ".HudTakeovers", "#CommendNotification", "#ToastManager", "#EscapeMenu",
        "#CitadelPartyContainer", "#CitadelHudCombatLog", "#PopupManager", ".RadialsRoot", "HudPerfStatsBasics" };

    public static BuildResult Apply(string addons, double scale)
    {
        var ours = Painter.FindOurs(addons, Marker)?.File;
        var taken = Painter.ActiveFiles(addons, ours);
        var name = Styles.Select(s => $"panorama/styles/{s}.vcss_c").FirstOrDefault(s => !taken.Contains(s))
            ?? throw new InvalidDataException("your other mods change every HUD style file that could be used.");
        // A scale on the HUD's top panel (CitadelHud) had no visible effect in game, so each panel directly inside it gets one.
        // Its own layout size grows by the same amount, back to 16:9.
        var rule = $"{string.Join(",", Parts.Select(p => "CitadelHud " + p))}{{ui-scale: {(scale * 100).ToString("0.###", CultureInfo.InvariantCulture)}% 100% 100%;}}";
        var css = Add(Vpk.FromGame(Path.GetDirectoryName(addons)!, name), rule + Reset(Css(Painter.ReadActive(addons, "panorama/styles/hud.vcss_c"))));
        var files = new List<(string, byte[])> { (name, css), (Marker, Encoding.UTF8.GetBytes("Made with Hero Painter\n")) };
        return Painter.Install(addons, Marker, tmp => { Vpk.Write(tmp, files); return (1, 0, new HashSet<string> { name }); });
    }

    static string Css(byte[] f)
    {
        for (int p = 8 + BitConverter.ToInt32(f, 8), n = BitConverter.ToInt32(f, 12); n-- > 0; p += 12)
            if (Encoding.ASCII.GetString(f, p, 4) == "DATA") return Encoding.Latin1.GetString(f, p + 4 + BitConverter.ToInt32(f, p + 4) + 6, BitConverter.ToInt32(f, p + 8) - 6);
        return "";
    }

    /// <summary>
    /// The game still sees a narrow window and uses its 4:3 or 16:10 positions, which don't fit a HUD laid out as 16:9.
    /// This puts the normal values of those same properties back, with a more specific selector.
    /// </summary>
    static string Reset(string css)
    {
        var rules = Regex.Matches(css, @"([^{};]*)\{([^{}]*)\}").Select(m => (On: m.Groups[1].Value.Split(',').Select(x => x.Trim()).ToArray(),
            Props: m.Groups[2].Value.Split(';').Select(x => x.Split(':', 2)).Where(x => x.Length == 2).Select(x => (Key: x[0].Trim(), Value: x[1].Trim())).ToArray())).ToList();
        var o = new StringBuilder(); var done = new HashSet<string>();
        foreach (var (on, props) in rules)
            foreach (var m in on.Select(x => Regex.Match(x, @"^\.(AspectRatio(?:4x3|16x10)) (.+)$")).Where(m => m.Success && done.Add(m.Value)))
            {
                var normal = rules.Where(r => r.On.Contains(m.Groups[2].Value)).SelectMany(r => r.Props).ToList();
                string? Of(string key) => normal.LastOrDefault(x => x.Key == key).Value
                    ?? (key == "ui-scale" ? "100%" : key == "transform" ? "translateX(0px)" : key.StartsWith("margin-") ? "0px" : null);
                var back = rules.Where(r => r.On.Contains(m.Value)).SelectMany(r => r.Props).Select(x => x.Key).Distinct().Where(k => Of(k) != null).Select(k => $"{k}: {Of(k)};");
                o.Append($".{m.Groups[1].Value} .HudCore {m.Groups[2].Value}{{{string.Concat(back)}}}");
            }
        return o.ToString();
    }

    public static void Remove(string? addons) { if (Directory.Exists(addons) && Painter.FindOurs(addons, Marker) is { } p) File.Delete(p.File); }

    /// <summary>Adds a rule to the end of a compiled style file. Its DATA block is a short header followed by plain text.</summary>
    static byte[] Add(byte[] f, string rule) => Resource.Change(f, "DATA", d => d.Concat(Encoding.UTF8.GetBytes(rule)).ToArray());
}

/// <summary>Valve's compiled files: a small table of blocks, then the blocks.</summary>
public static class Resource
{
    public static byte[] Change(byte[] f, string block, Func<byte[], byte[]> edit)
    {
        int table = 8 + BitConverter.ToInt32(f, 8), n = BitConverter.ToInt32(f, 12);
        var b = Enumerable.Range(0, n).Select(i => { int p = table + i * 12; return (P: p, At: p + 4 + BitConverter.ToInt32(f, p + 4), Len: BitConverter.ToInt32(f, p + 8)); }).ToArray();
        var o = new MemoryStream(); o.Write(f, 0, b.Min(x => x.At)); var fix = new List<(int, int)>(); bool found = false;
        foreach (var x in b.OrderBy(x => x.At))
        {
            while (o.Length % 16 != 0) o.WriteByte(0);
            int at = (int)o.Length; var d = f.AsSpan(x.At, x.Len).ToArray();
            if (Encoding.ASCII.GetString(f, x.P, 4) == block) { d = edit(d); found = true; }
            o.Write(d);
            fix.Add((x.P + 4, at - (x.P + 4))); fix.Add((x.P + 8, d.Length));
        }
        if (!found) throw new InvalidDataException("one of the game's files has an unknown format.");
        var r = o.ToArray(); BitConverter.GetBytes(r.Length).CopyTo(r, 0);
        foreach (var (p, v) in fix) BitConverter.GetBytes(v).CopyTo(r, p);
        return r;
    }
}
