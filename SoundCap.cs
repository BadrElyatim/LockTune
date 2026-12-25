using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HeroPainter;

/// <summary>
/// Makes nearly every playing sound update about 60 times a second instead of once per frame.
/// Deadlock's own script already tells far away sounds to wait before their next update; this uses the same step for the others.
/// </summary>
public static class SoundCap
{
    public const string Marker = "hero_painter_soundcap.txt";
    const string Script = "soundstacks/soundstacks_citadel_base_3d.vsndstck_c", Wait = "0.016";

    static byte[] Source(string addons) => Vpk.FromGame(Path.GetDirectoryName(addons)!, Script);
    static string Id(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    public static bool Installed(string? addons) => Directory.Exists(addons) && Painter.FindOurs(addons, Marker) != null;

    public static BuildResult Apply(string addons)
    {
        var src = Source(addons);
        var files = new List<(string, byte[])> { (Script, Edit(src)), (Marker, Encoding.UTF8.GetBytes("Made with LockTune\nsource=" + Id(src) + "\n")) };
        return Painter.Install(addons, Marker, tmp => { Vpk.Write(tmp, files); return (1, 0, new HashSet<string> { Script }); });
    }

    public static void Remove(string? addons) { if (Directory.Exists(addons) && Painter.FindOurs(addons, Marker) is { } p) File.Delete(p.File); }

    /// <summary>A game update can change the script. An old copy must not stay in its place, so the pack is made again, or removed if that fails.</summary>
    public static bool Refresh(string addons)
    {
        if (Painter.FindOurs(addons, Marker) is not { } p) return false;
        byte[] now = Source(addons);
        using (var s = File.OpenRead(p.File))
        {
            var m = Vpk.ReadTree(s, out long st).First(e => e.Path == Marker);
            if (Encoding.UTF8.GetString(Vpk.ReadFile(s, st, m)).Contains(Id(now))) return false;
        }
        try { Apply(addons); } catch (InvalidDataException) { File.Delete(p.File); throw; }
        return true;
    }

    static byte[] Edit(byte[] file) => Resource.Change(file, "DATA", EditKv3);

    static InvalidDataException Unknown() => new("Deadlock's sound script has changed and this version of LockTune doesn't know it.");

    // Binary KV3 version 5: a 120 byte header, then two LZ4 blocks. The first holds the text table, the second the tree, where every name and text is a 4 byte index.
    static byte[] EditKv3(byte[] x)
    {
        int H(int i) => BinaryPrimitives.ReadInt32LittleEndian(x.AsSpan(20 + i * 4));
        if (x.Length < 120 || x[0] != 5 || x[1] != (byte)'3' || H(0) != 1 || 120 + H(14) + H(16) != x.Length) throw Unknown();
        var text = Unpack(x.AsSpan(120, H(14)), H(13)); var tree = Unpack(x.AsSpan(120 + H(14), H(16)), H(15));
        int count = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan((H(2) + H(11) * 2 + 3) & ~3));
        var str = new List<string>(); var at = new List<int>();
        for (int p = 0, e; str.Count < count; p = e + 1) { e = Array.IndexOf(text, (byte)0, p); at.Add(p); str.Add(Encoding.UTF8.GetString(text, p, e - p)); }
        var ints = Enumerable.Range(0, tree.Length / 4).Select(i => BinaryPrimitives.ReadInt32LittleEndian(tree.AsSpan(i * 4))).ToArray();
        int Find(params string[] seq) // where these texts follow each other; exactly once
        {
            var v = seq.Select(s => str.IndexOf(s)).ToArray(); if (v.Contains(-1)) throw Unknown();
            var hits = Enumerable.Range(0, ints.Length - v.Length + 1).Where(i => ints.AsSpan(i, v.Length).SequenceEqual(v)).ToArray();
            return hits.Length == 1 ? hits[0] + v.Length - 1 : throw Unknown();
        }
        void Set(int i, int value) => BinaryPrimitives.WriteInt32LittleEndian(tree.AsSpan(i * 4), value);

        // The wait step ran only for far away sounds: now it runs for every sound that isn't being stopped.
        int run = str.IndexOf("@get_event_info.output_unstopped"); if (run < 0) throw Unknown();
        int step = Find("name", "set_culling_wait_time", "input_execute", "@culling_and_unstopped.output");
        // The wait for the other sounds was "none". The table has no text for the new number, so it takes the place of a help text that only Valve's editor shows.
        int none = Find("name", "culling_think_time_switch", "operator", "ctrl_switch_float", "input_switch", "@culling_and_unstopped.output", "input1", "-1.000000");
        int help = str.IndexOf("property_help"), spare = -1;
        for (int i = 0; i + 1 < ints.Length && spare < 0; i++)
            if (ints[i] == help && ints[i + 1] is var t && t >= 0 && t < count && str[t].Length is >= 5 and <= 40 && str[t].Contains(' ') && ints.Count(n => n == t) == 1) spare = t;
        if (help < 0 || spare < 0) throw Unknown();
        Encoding.ASCII.GetBytes(Wait.PadRight(str[spare].Length, '0')).CopyTo(text, at[spare]);
        for (int i = 0, n = Encoding.UTF8.GetByteCount(str[spare]); i < n; i++) if (i >= str[spare].Length) text[at[spare] + i] = (byte)'0';
        Set(step, run); Set(none, spare);

        byte[] a = Pack(text), b = Pack(tree); var o = new byte[120 + a.Length + b.Length];
        x.AsSpan(0, 120).CopyTo(o); a.CopyTo(o, 120); b.CopyTo(o, 120 + a.Length);
        foreach (var (i, v) in new[] { (8, a.Length + b.Length), (14, a.Length), (16, b.Length) }) BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(20 + i * 4), v);
        return o;
    }

    static byte[] Unpack(ReadOnlySpan<byte> s, int size)
    {
        var o = new byte[size]; int i = 0, n = 0;
        try
        {
            while (i < s.Length)
            {
                int t = s[i++], lit = t >> 4, len = t & 15;
                if (lit == 15) { int c; do { c = s[i++]; lit += c; } while (c == 255); }
                s.Slice(i, lit).CopyTo(o.AsSpan(n)); i += lit; n += lit;
                if (i >= s.Length) break;
                int back = s[i] | s[i + 1] << 8; i += 2;
                if (len == 15) { int c; do { c = s[i++]; len += c; } while (c == 255); }
                for (len += 4; len > 0; len--, n++) o[n] = o[n - back];
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { throw Unknown(); }
        return n == size ? o : throw Unknown();
    }

    /// <summary>A valid LZ4 block that stores the bytes as they are.</summary>
    static byte[] Pack(byte[] d)
    {
        var o = new MemoryStream(); int n = d.Length;
        o.WriteByte((byte)(Math.Min(n, 15) << 4));
        if (n >= 15) { n -= 15; for (; n >= 255; n -= 255) o.WriteByte(255); o.WriteByte((byte)n); }
        o.Write(d); return o.ToArray();
    }
}
