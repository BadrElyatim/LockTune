using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace HeroPainter;

/// <summary>Decoded audio: one float array per channel, -1..1.</summary>
public sealed record Pcm(int Rate, float[][] Channels)
{
    public int Length => Channels[0].Length;

    public static Pcm Load(string file, double maxSeconds)
    {
        var b = File.ReadAllBytes(file);
        try { return file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? Wav(b, maxSeconds) : new Vorbis(b).Decode(maxSeconds); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException) { throw new InvalidDataException("Damaged sound file."); }
    }

    static Pcm Wav(byte[] b, double maxSeconds)
    {
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") throw new InvalidDataException("Not a WAV file.");
        int fmt = 0, ch = 0, rate = 0, bits = 0;
        for (int p = 12; p + 8 <= b.Length;)
        {
            var id = Encoding.ASCII.GetString(b, p, 4);
            int n = Math.Min(BitConverter.ToInt32(b, p + 4), b.Length - p - 8);
            p += 8;
            if (id == "fmt ")
            {
                fmt = BitConverter.ToUInt16(b, p); ch = BitConverter.ToUInt16(b, p + 2); rate = BitConverter.ToInt32(b, p + 4); bits = BitConverter.ToUInt16(b, p + 14);
                if (fmt == 0xFFFE) fmt = BitConverter.ToUInt16(b, p + 24);
            }
            else if (id == "data" && ch > 0)
            {
                if (!(fmt == 1 && bits is 8 or 16 or 24 or 32) && !(fmt == 3 && bits == 32)) throw new InvalidDataException("Unsupported WAV format.");
                int w = bits / 8, len = Math.Min(n / (w * ch), (int)(maxSeconds * rate));
                var o = Enumerable.Range(0, ch).Select(_ => new float[len]).ToArray();
                for (int i = 0; i < len; i++)
                    for (int c = 0; c < ch; c++)
                    {
                        int q = p + (i * ch + c) * w;
                        o[c][i] = fmt == 3 ? BitConverter.ToSingle(b, q) : w switch
                        {
                            1 => (b[q] - 128) / 128f,
                            2 => BitConverter.ToInt16(b, q) / 32768f,
                            3 => ((b[q] << 8 | b[q + 1] << 16 | b[q + 2] << 24) >> 8) / 8388608f,
                            _ => BitConverter.ToInt32(b, q) / 2147483648f,
                        };
                    }
                return new Pcm(rate, o);
            }
            p += n + (n & 1);
        }
        throw new InvalidDataException("No audio in this WAV file.");
    }

    /// <summary>
    /// Very short clicks can have a high peak and still be too quiet to notice over gunfire. Those are turned up,
    /// with the peaks rounded off, until their loudest 0.1 s carries as much as a normal hit sound. Others stay as they are.
    /// </summary>
    public Pcm Loud(double want = 0.21)
    {
        int w = Math.Max(1, Rate / 10);
        var mix = Enumerable.Range(0, Length).Select(i => Channels.Average(c => c[i])).ToArray();
        float max = mix.Length == 0 ? 0 : mix.Max(Math.Abs);
        if (max <= 1e-5f) return this;
        float[] Up(double g) => mix.Select(v =>
        {
            double x = Math.Abs(v / max * g), y = x <= 0.5 ? x : 0.5 + 0.5 * Math.Tanh((x - 0.5) / 0.5);
            return (float)(v < 0 ? -y : y);
        }).ToArray();
        double Level(float[] s)
        {
            double sum = 0, top = 0;
            for (int i = 0; i < s.Length; i++) { sum += s[i] * s[i]; if (i >= w) sum -= s[i - w] * s[i - w]; top = Math.Max(top, sum); }
            return Math.Sqrt(top / w) / s.Max(Math.Abs);
        }
        if (Level(mix) >= want) return this;
        double lo = 1, hi = 20;
        for (int i = 0; i < 20; i++) { double g = (lo + hi) / 2; if (Level(Up(g)) < want) lo = g; else hi = g; }
        return new Pcm(Rate, new[] { Up(hi) });
    }

    /// <summary>16-bit mono samples, with the loudest point brought to the given peak.</summary>
    public byte[] Mono16(float peak)
    {
        var mix = Enumerable.Range(0, Length).Select(i => Channels.Average(c => c[i])).ToArray();
        float max = mix.Length == 0 ? 0 : mix.Max(Math.Abs), g = max > 1e-5f ? peak / max : 0;
        var o = new byte[mix.Length * 2];
        for (int i = 0; i < mix.Length; i++)
            BitConverter.TryWriteBytes(o.AsSpan(i * 2), (short)Math.Clamp(MathF.Round(mix[i] * g * 32767), -32768, 32767));
        return o;
    }

    public byte[] ToWav(float peak)
    {
        var d = Mono16(peak);
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + d.Length); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(d.Length); w.Write(d);
        return ms.ToArray();
    }

    /// <summary>The same sound at another rate, interpolated. Valve's own compiler also turns everything into 44100 Hz.</summary>
    public Pcm At(int rate)
    {
        if (rate == Rate) return this;
        int n = (int)((long)Length * rate / Rate); double step = (double)Rate / rate;
        return new Pcm(rate, Channels.Select(c => Enumerable.Range(0, n).Select(i =>
        {
            double at = i * step; int k = (int)at; float f = (float)(at - k);
            return c[k] * (1 - f) + c[Math.Min(k + 1, c.Length - 1)] * f;
        }).ToArray()).ToArray());
    }

    /// <summary>A compiled Source 2 sound: a fixed 44100 Hz, 16-bit mono header with this sound's length filled in.</summary>
    public byte[] ToVsnd(float peak)
    {
        if (Rate != 44100) return At(44100).ToVsnd(peak);
        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("sound_header.bin")!;
        var d = Mono16(peak);
        var f = new byte[res.Length + d.Length];
        res.ReadExactly(f, 0, (int)res.Length);
        // The header's data is stored as plain bytes, so these places are fixed.
        BitConverter.GetBytes(Length).CopyTo(f, 1284);
        BitConverter.GetBytes(d.Length).CopyTo(f, 1304);
        BitConverter.GetBytes((double)((float)Length / Rate)).CopyTo(f, 1328);
        d.CopyTo(f, (int)res.Length);
        return f;
    }
}

/// <summary>Small Ogg Vorbis decoder, written from the Vorbis I specification. Meant for short sounds.</summary>
public sealed class Vorbis
{
    readonly List<byte[]> _packets = new();
    long _end = -1;
    byte[] _b = Array.Empty<byte>();
    int _bit;
    bool Eop => _bit > _b.Length * 8;

    public Vorbis(byte[] f)
    {
        var cur = new MemoryStream();
        uint? serial = null;
        for (int p = 0; p + 27 <= f.Length;)
        {
            if (f[p] != 'O' || f[p + 1] != 'g' || f[p + 2] != 'g' || f[p + 3] != 'S') throw new InvalidDataException("Not an Ogg sound.");
            uint ser = BitConverter.ToUInt32(f, p + 14); long gran = BitConverter.ToInt64(f, p + 6);
            int n = f[p + 26], q = p + 27 + n;
            serial ??= ser;
            for (int i = 0; i < n; i++)
            {
                int l = f[p + 27 + i], take = Math.Min(l, f.Length - q);
                if (ser == serial) { cur.Write(f, q, take); if (l < 255) { _packets.Add(cur.ToArray()); cur.SetLength(0); } }
                q += take;
            }
            if (ser == serial && gran >= 0) _end = gran;
            p = q;
        }
        if (_packets.Count < 4) throw new InvalidDataException("No audio in this sound.");
    }

    int Bits(int n)
    {
        int v = 0;
        for (int i = 0; i < n; i++, _bit++)
            if (_bit >> 3 < _b.Length && (_b[_bit >> 3] >> (_bit & 7) & 1) != 0) v |= 1 << i;
        return v;
    }
    void Open(byte[] b, int skipBytes = 0) { _b = b; _bit = skipBytes * 8; }
    static int ILog(int v) { int r = 0; while (v > 0) { r++; v >>= 1; } return r; }

    sealed class Book { public int Dim; public List<int[]> Tree = new() { new[] { 0, 0 } }; public float[][]? Vq; public int Only = -1; }
    sealed class Floor { public int[] Part = Array.Empty<int>(), Dim = Array.Empty<int>(), Sub = Array.Empty<int>(), Master = Array.Empty<int>(); public int[][] Books = Array.Empty<int[]>(); public int Mult; public int[] X = Array.Empty<int>(), Order = Array.Empty<int>(), Low = Array.Empty<int>(), High = Array.Empty<int>(); }
    sealed class Residue { public int Type, Begin, End, Size, Classes, ClassBook; public int[][] Books = Array.Empty<int[]>(); }
    sealed class Mapping { public (int M, int A)[] Couple = Array.Empty<(int, int)>(); public int[] Mux = Array.Empty<int>(), Floor = Array.Empty<int>(), Res = Array.Empty<int>(); }

    int _ch, _rate, _n0, _n1;
    Book[] _books = Array.Empty<Book>(); Floor[] _floors = Array.Empty<Floor>(); Residue[] _res = Array.Empty<Residue>(); Mapping[] _maps = Array.Empty<Mapping>();
    (bool Long, int Map)[] _modes = Array.Empty<(bool, int)>();

    int Code(Book b)
    {
        if (b.Only >= 0) { Bits(1); return b.Only; }
        int n = 0;
        while (true)
        {
            n = b.Tree[n][Bits(1)];
            if (Eop) return -1;
            if (n < 0) return ~n;
            if (n == 0) throw new InvalidDataException("Damaged sound file.");
        }
    }

    Book ReadBook()
    {
        if (Bits(24) != 0x564342) throw new InvalidDataException("Damaged sound file.");
        var b = new Book { Dim = Bits(16) };
        int n = Bits(24);
        var len = new int[n];
        if (Bits(1) == 1)
            for (int i = 0, l = Bits(5) + 1; i < n; l++) { int c = Bits(ILog(n - i)); for (int k = 0; k < c; k++) len[i++] = l; }
        else
        {
            bool sparse = Bits(1) == 1;
            for (int i = 0; i < n; i++) if (!sparse || Bits(1) == 1) len[i] = Bits(5) + 1;
        }
        if (len.Count(x => x > 0) == 1) b.Only = Array.FindIndex(len, x => x > 0);
        else
        {
            // Each entry takes the lowest free code of its length.
            bool Put(int node, int depth, int entry)
            {
                for (int side = 0; side < 2; side++)
                {
                    int c = b.Tree[node][side];
                    if (depth == 1) { if (c != 0) continue; b.Tree[node][side] = ~entry; return true; }
                    if (c < 0) continue;
                    if (c == 0) { b.Tree.Add(new[] { 0, 0 }); c = b.Tree[node][side] = b.Tree.Count - 1; }
                    if (Put(c, depth - 1, entry)) return true;
                }
                return false;
            }
            for (int i = 0; i < n; i++) if (len[i] > 0 && !Put(0, len[i], i)) throw new InvalidDataException("Damaged sound file.");
        }
        int type = Bits(4);
        if (type is 1 or 2)
        {
            float F() { uint v = (uint)Bits(32); double m = v & 0x1FFFFF; return (float)((v >> 31 != 0 ? -m : m) * Math.Pow(2, (int)(v >> 21 & 0x3FF) - 788)); }
            float min = F(), delta = F(); int bits = Bits(4) + 1; bool seq = Bits(1) == 1;
            int count = n * b.Dim;
            if (type == 1) { count = 0; while (Power(count + 1, b.Dim) <= n) count++; }
            var m = new int[count]; for (int i = 0; i < count; i++) m[i] = Bits(bits);
            b.Vq = new float[n][];
            for (int e = 0; e < n; e++)
            {
                var v = b.Vq[e] = new float[b.Dim]; float last = 0; long div = 1;
                for (int d = 0; d < b.Dim; d++)
                {
                    v[d] = m[type == 1 ? (int)(e / div % count) : e * b.Dim + d] * delta + min + last;
                    if (seq) last = v[d];
                    div *= count;
                }
            }
        }
        return b;
    }
    static long Power(long v, int p) { long r = 1; while (p-- > 0 && r < int.MaxValue) r *= v; return r; }

    Floor ReadFloor()
    {
        if (Bits(16) != 1) throw new InvalidDataException("Unsupported sound type.");
        var f = new Floor { Part = new int[Bits(5)] };
        for (int i = 0; i < f.Part.Length; i++) f.Part[i] = Bits(4);
        int classes = f.Part.Length == 0 ? 0 : f.Part.Max() + 1;
        f.Dim = new int[classes]; f.Sub = new int[classes]; f.Master = new int[classes]; f.Books = new int[classes][];
        for (int c = 0; c < classes; c++)
        {
            f.Dim[c] = Bits(3) + 1; f.Sub[c] = Bits(2);
            if (f.Sub[c] > 0) f.Master[c] = Bits(8);
            f.Books[c] = new int[1 << f.Sub[c]];
            for (int k = 0; k < f.Books[c].Length; k++) f.Books[c][k] = Bits(8) - 1;
        }
        f.Mult = Bits(2) + 1;
        int range = Bits(4);
        var x = new List<int> { 0, 1 << range };
        foreach (int c in f.Part) for (int k = 0; k < f.Dim[c]; k++) x.Add(Bits(range));
        f.X = x.ToArray();
        f.Order = Enumerable.Range(0, x.Count).OrderBy(i => x[i]).ToArray();
        f.Low = new int[x.Count]; f.High = new int[x.Count];
        for (int i = 2; i < x.Count; i++)
        {
            f.Low[i] = Enumerable.Range(0, i).Where(j => x[j] < x[i]).MaxBy(j => x[j]);
            f.High[i] = Enumerable.Range(0, i).Where(j => x[j] > x[i]).MinBy(j => x[j]);
        }
        return f;
    }

    void Setup()
    {
        Open(_packets[0], 7);
        if (Encoding.ASCII.GetString(_packets[0], 1, 6) != "vorbis" || Bits(32) != 0) throw new InvalidDataException("Not a Vorbis sound.");
        _ch = Bits(8); _rate = Bits(32); Bits(32); Bits(32); Bits(32); _n0 = 1 << Bits(4); _n1 = 1 << Bits(4);
        Open(_packets[2], 7);
        _books = new Book[Bits(8) + 1]; for (int i = 0; i < _books.Length; i++) _books[i] = ReadBook();
        for (int i = Bits(6) + 1; i > 0; i--) Bits(16);
        _floors = new Floor[Bits(6) + 1]; for (int i = 0; i < _floors.Length; i++) _floors[i] = ReadFloor();
        _res = new Residue[Bits(6) + 1];
        for (int i = 0; i < _res.Length; i++)
        {
            var r = _res[i] = new Residue { Type = Bits(16), Begin = Bits(24), End = Bits(24), Size = Bits(24) + 1, Classes = Bits(6) + 1, ClassBook = Bits(8) };
            var casc = new int[r.Classes];
            for (int c = 0; c < casc.Length; c++) { int lo = Bits(3); casc[c] = lo | (Bits(1) == 1 ? Bits(5) << 3 : 0); }
            r.Books = casc.Select(c => Enumerable.Range(0, 8).Select(k => (c >> k & 1) != 0 ? Bits(8) : -1).ToArray()).ToArray();
        }
        _maps = new Mapping[Bits(6) + 1];
        for (int i = 0; i < _maps.Length; i++)
        {
            Bits(16);
            var m = _maps[i] = new Mapping { Mux = new int[_ch] };
            int sub = Bits(1) == 1 ? Bits(4) + 1 : 1;
            if (Bits(1) == 1)
            {
                m.Couple = new (int, int)[Bits(8) + 1]; int w = ILog(_ch - 1);
                for (int k = 0; k < m.Couple.Length; k++) { int a = Bits(w); m.Couple[k] = (a, Bits(w)); }
            }
            Bits(2);
            if (sub > 1) for (int c = 0; c < _ch; c++) m.Mux[c] = Bits(4);
            m.Floor = new int[sub]; m.Res = new int[sub];
            for (int k = 0; k < sub; k++) { Bits(8); m.Floor[k] = Bits(8); m.Res[k] = Bits(8); }
        }
        _modes = new (bool, int)[Bits(6) + 1];
        for (int i = 0; i < _modes.Length; i++) { bool l = Bits(1) == 1; Bits(32); _modes[i] = (l, Bits(8)); }
    }

    static readonly float[] Db = Enumerable.Range(0, 256).Select(i => (float)Math.Pow(10, (i - 255) * 140.0 / 256 / 20)).ToArray();

    float[]? FloorCurve(Floor f, int n)
    {
        if (Bits(1) == 0) return null;
        int range = new[] { 256, 128, 86, 64 }[f.Mult - 1], bits = ILog(range - 1);
        var y = new List<int> { Bits(bits), Bits(bits) };
        foreach (int c in f.Part)
        {
            int v = f.Sub[c] > 0 ? Code(_books[f.Master[c]]) : 0;
            for (int k = 0; k < f.Dim[c]; k++, v >>= f.Sub[c])
            {
                int bk = f.Books[c][v & ((1 << f.Sub[c]) - 1)];
                y.Add(bk >= 0 ? Code(_books[bk]) : 0);
            }
        }
        if (Eop) return null;
        int cnt = f.X.Length; var fin = new int[cnt]; var used = new bool[cnt];
        fin[0] = y[0]; fin[1] = y[1]; used[0] = used[1] = true;
        for (int i = 2; i < cnt; i++)
        {
            int l = f.Low[i], h = f.High[i], dy = fin[h] - fin[l], adx = f.X[h] - f.X[l], off = Math.Abs(dy) * (f.X[i] - f.X[l]) / adx;
            int pred = dy < 0 ? fin[l] - off : fin[l] + off, v = y[i], hi = range - pred, room = Math.Min(hi, pred) * 2;
            if (v == 0) { fin[i] = pred; continue; }
            used[i] = used[l] = used[h] = true;
            fin[i] = v >= room ? (hi > pred ? v - pred + pred : pred - v + hi - 1) : (v & 1) != 0 ? pred - (v + 1) / 2 : pred + v / 2;
        }
        var o = new float[n];
        int lx = 0, ly = Math.Clamp(fin[f.Order[0]], 0, range - 1) * f.Mult;
        foreach (int i in f.Order.Skip(1))
        {
            if (!used[i]) continue;
            int hx = f.X[i], hy = Math.Clamp(fin[i], 0, range - 1) * f.Mult;
            int dy = hy - ly, adx = hx - lx, bas = dy / adx, sy = dy < 0 ? bas - 1 : bas + 1, ady = Math.Abs(dy) - Math.Abs(bas) * adx, err = 0, yy = ly;
            for (int x = lx; x < hx; x++)
            {
                if (x > lx) { err += ady; if (err >= adx) { err -= adx; yy += sy; } else yy += bas; }
                if (x < n) o[x] = Db[Math.Clamp(yy, 0, 255)];
            }
            lx = hx; ly = hy;
        }
        for (int x = lx; x < n; x++) o[x] = Db[Math.Clamp(ly, 0, 255)];
        return o;
    }

    void ReadResidue(Residue r, float[][] v, bool[] skip, int n)
    {
        if (r.Type == 2)
        {
            if (skip.All(x => x)) return;
            var one = new float[n * v.Length];
            Partitions(r, new[] { one }, new[] { false }, one.Length);
            for (int i = 0; i < one.Length; i++) v[i % v.Length][i / v.Length] = one[i];
        }
        else Partitions(r, v, skip, n);
    }

    void Partitions(Residue r, float[][] v, bool[] skip, int size)
    {
        int begin = Math.Min(r.Begin, size), end = Math.Min(r.End, size), parts = (end - begin) / r.Size;
        var cb = _books[r.ClassBook];
        var cls = v.Select(_ => new int[parts + cb.Dim]).ToArray();
        for (int pass = 0; pass < 8; pass++)
            for (int p = 0; p < parts;)
            {
                if (pass == 0)
                    for (int c = 0; c < v.Length; c++)
                    {
                        if (skip[c]) continue;
                        int t = Code(cb); if (t < 0) return;
                        for (int i = cb.Dim - 1; i >= 0; i--) { cls[c][p + i] = t % r.Classes; t /= r.Classes; }
                    }
                for (int i = 0; i < cb.Dim && p < parts; i++, p++)
                    for (int c = 0; c < v.Length; c++)
                    {
                        if (skip[c]) continue;
                        int bk = r.Books[cls[c][p]][pass]; if (bk < 0) continue;
                        var b = _books[bk]; int at = begin + p * r.Size;
                        if (b.Vq == null) throw new InvalidDataException("Damaged sound file.");
                        int step = r.Size / b.Dim;
                        for (int k = 0; k < step; k++)
                        {
                            int e = Code(b); if (e < 0) return;
                            for (int d = 0; d < b.Dim; d++) v[c][r.Type == 0 ? at + k + d * step : at + k * b.Dim + d] += b.Vq[e][d];
                        }
                    }
            }
    }

    readonly Dictionary<int, float[]> _cos = new();
    float[] Imdct(float[] x, int n)
    {
        if (!_cos.TryGetValue(n, out var t)) _cos[n] = t = Enumerable.Range(0, 4 * n).Select(i => (float)Math.Cos(Math.PI / (2 * n) * i)).ToArray();
        var o = new float[n]; int mask = 4 * n - 1, top = Array.FindLastIndex(x, z => z != 0) + 1;
        for (int i = 0; i < n; i++)
        {
            int a = 2 * i + 1 + n / 2, ph = a & mask, st = 2 * a & mask; float s = 0;
            for (int k = 0; k < top; k++) { s += x[k] * t[ph]; ph = ph + st & mask; }
            o[i] = s;
        }
        return o;
    }

    public Pcm Decode(double maxSeconds)
    {
        Setup();
        long limit = (long)(maxSeconds * _rate), centre = 0; int prev = 0;
        var o = Enumerable.Range(0, _ch).Select(_ => new List<float>()).ToArray();
        foreach (var pk in _packets.Skip(3))
        {
            Open(pk);
            if (pk.Length == 0 || Bits(1) != 0) continue;
            var (lng, map) = _modes[Bits(ILog(_modes.Length - 1))];
            int n = lng ? _n1 : _n0; bool pl = lng && Bits(1) == 1, nl = lng && Bits(1) == 1;
            var m = _maps[map];
            var floor = new float[_ch][]; var skip = new bool[_ch];
            for (int c = 0; c < _ch; c++) { floor[c] = FloorCurve(_floors[m.Floor[m.Mux[c]]], n / 2)!; skip[c] = floor[c] == null; }
            var silent = (bool[])skip.Clone();
            foreach (var (a, b) in m.Couple) if (!skip[a] || !skip[b]) skip[a] = skip[b] = false;
            var v = Enumerable.Range(0, _ch).Select(_ => new float[n / 2]).ToArray();
            for (int s = 0; s < m.Res.Length; s++)
            {
                var ix = Enumerable.Range(0, _ch).Where(c => m.Mux[c] == s).ToArray();
                if (ix.Length > 0) ReadResidue(_res[m.Res[s]], ix.Select(c => v[c]).ToArray(), ix.Select(c => skip[c]).ToArray(), n / 2);
            }
            foreach (var (mi, ai) in m.Couple.Reverse())
                for (int i = 0; i < n / 2; i++)
                {
                    float M = v[mi][i], A = v[ai][i];
                    (v[mi][i], v[ai][i]) = M > 0 ? A > 0 ? (M, M - A) : (M + A, M) : A > 0 ? (M, M + A) : (M - A, M);
                }
            if (prev > 0) centre += prev / 4 + n / 4;
            long at = centre - n / 2;
            for (int c = 0; c < _ch; c++)
            {
                while (o[c].Count < centre + n / 2) o[c].Add(0);
                if (silent[c]) continue;
                for (int i = 0; i < n / 2; i++) v[c][i] *= floor[c][i];
                var w = Imdct(v[c], n);
                for (int i = 0; i < n; i++)
                {
                    bool left = i < n / 2; int size = lng && !(left ? pl : nl) ? _n0 : n;
                    int j = (left ? i - (n / 4 - size / 4) : n - 1 - i - (n / 4 - size / 4));
                    if (j < 0 || at + i < 0) continue;
                    float win = j >= size / 2 ? 1 : (float)Math.Sin(Math.PI / 2 * Math.Pow(Math.Sin((j + 0.5) / size * Math.PI), 2));
                    o[c][(int)(at + i)] += w[i] * win;
                }
            }
            prev = n;
            if (centre >= limit) break;
        }
        int len = (int)Math.Min(Math.Min(centre, limit), _end >= 0 ? _end : long.MaxValue);
        return new Pcm(_rate, o.Select(x => x.Take(len).ToArray()).ToArray());
    }
}
