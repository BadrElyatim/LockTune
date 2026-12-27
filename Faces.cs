using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HeroPainter;

/// <summary>The small hero pictures, read from the game on this PC. They are only kept in memory and never copied anywhere.</summary>
public static class Faces
{
    static readonly (string Hero, string File)[] Map =
    {
        ("Abrams", "bull"), ("Apollo", "fencer"), ("Baba", "baba"), ("Bebop", "bebop"), ("Billy", "punkgoat"), ("Calico", "nano"), ("Celeste", "unicorn"),
        ("Deadman Danny", "deadpack"), ("Drifter", "drifter"), ("Dynamo", "sumo"), ("Graves", "necro"), ("Grey Talon", "archer"), ("Haze", "haze"), ("Holliday", "astro"),
        ("Infernus", "inferno"), ("Ivy", "tengu"), ("Kelvin", "kelvin"), ("Lady Geist", "spectre"), ("Lash", "lash"), ("McGinnis", "engineer"), ("Mina", "vampirebat"),
        ("Mirage", "mirage"), ("Mo & Krill", "digger"), ("Nurse Harrow", "nurse"), ("Paige", "bookworm"), ("Paradox", "chrono"), ("Pocket", "synth"), ("Rat King", "ratking"),
        ("Raven", "operative"), ("Rem", "familiar"), ("Seven", "gigawatt"), ("Shiv", "shiv"), ("Silver", "werewolf"), ("Sinclair", "magician"), ("Solomon", "chessmaster"),
        ("The Doorman", "doorman"), ("Venator", "priest"), ("Victor", "frank"), ("Vindicta", "hornet"), ("Violet", "artist"), ("Viscous", "viscous"), ("Vyper", "kali"),
        ("Warden", "warden"), ("Wraith", "wraith"), ("Yamato", "yamato"),
    };
    static string At(string file, string kind) => $"panorama/images/heroes/{file}_sm_{kind}.vtex_c";

    /// <summary>The pictures that could be read, by hero name. A hero without one is shown with their initials.</summary>
    public static Dictionary<string, ImageSource> Read(string citadel)
    {
        var all = new Dictionary<string, ImageSource>();
        try
        {
            var files = Vpk.FromGame(citadel, Map.SelectMany(m => new[] { At(m.File, "psd"), At(m.File, "png") }).ToHashSet());
            foreach (var (hero, file) in Map)
                if ((files.GetValueOrDefault(At(file, "psd")) ?? files.GetValueOrDefault(At(file, "png"))) is { } f && Decode(f) is { } img) all[hero] = img;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or IndexOutOfRangeException or ArgumentException) { }
        return all;
    }

    static ImageSource? Decode(byte[] f)
    {
        try
        {
            int size = BitConverter.ToInt32(f, 0), table = 8 + BitConverter.ToInt32(f, 8);
            for (int i = 0, n = BitConverter.ToInt32(f, 12); i < n; i++)
            {
                int p = table + i * 12; if (Encoding.ASCII.GetString(f, p, 4) != "DATA") continue;
                int d = p + 4 + BitConverter.ToInt32(f, p + 4), w = BitConverter.ToUInt16(f, d + 20), h = BitConverter.ToUInt16(f, d + 22), kind = f[d + 26];
                BitmapSource? img = null;
                if (kind == 28 && f.Length - size >= w * h * 4) img = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, f[^(w * h * 4)..], w * 4); // plain pixels; the full size comes last
                else if (kind == 16) img = BitmapDecoder.Create(new MemoryStream(f, size, f.Length - size), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]; // a png
                img?.Freeze(); return img;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or NotSupportedException or FileFormatException or OverflowException) { }
        return null;
    }
}
