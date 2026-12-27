using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace HeroPainter;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Arg(string n) { int i = Array.IndexOf(e.Args, n); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }
        bool flat = Array.IndexOf(e.Args, "--flat") >= 0; // KovaaK's look: solid colours without light or shadow
        // LockTune.exe --build out.vpk --colour #FF8000 [--hero "Shiv=#00FF00"] [--flat]   (no window)
        if (Arg("--build") is string file)
        {
            var per = new Dictionary<string, Rgb>();
            if (Arg("--hero")?.Split('=') is { Length: 2 } h && Rgb.TryParse(h[1], out var hc)) per[h[0]] = hc;
            if (!Rgb.TryParse(Arg("--colour"), out var c)) { Shutdown(2); return; }
            try { Painter.Build(file, c, per, flat); Shutdown(0); } catch { Shutdown(1); }
            return;
        }
        // LockTune.exe --apply addonsFolder --colour #FF8000 [--flat]   (no window; result in the exit code)
        if (Arg("--apply") is string dir)
        {
            if (!Rgb.TryParse(Arg("--colour"), out var c)) { Shutdown(2); return; }
            try { Shutdown(Painter.Apply(dir, c, new Dictionary<string, Rgb>(), flat).Overrides.Count > 0 ? 10 : 0); } catch { Shutdown(1); }
            return;
        }
        // LockTune.exe --wav in.ogg --out out.wav   (no window; checks the sound decoder)
        if (Arg("--wav") is string snd)
        {
            try
            {
                bool all = System.IO.Directory.Exists(snd); int bad = 0;
                System.Threading.Tasks.Parallel.ForEach(all ? System.IO.Directory.GetFiles(snd, "*.ogg") : new[] { snd }, f =>
                {
                    var to = all ? System.IO.Path.Combine(Arg("--out")!, System.IO.Path.GetFileNameWithoutExtension(f) + ".wav") : Arg("--out")!;
                    try { var p = Pcm.Load(f, 3); System.IO.File.WriteAllBytes(to, to.EndsWith("vsnd_c") ? p.ToVsnd(0.8f) : p.ToWav(0.8f)); }
                    catch (System.IO.InvalidDataException) { System.Threading.Interlocked.Increment(ref bad); }
                });
                Shutdown(bad == 0 ? 0 : 1);
            }
            catch { Shutdown(1); }
            return;
        }
        // LockTune.exe --sounds addonsFolder [--kovaaks folder]   (no window; writes the hit sound pack)
        if (Arg("--sounds") is string sdir)
        {
            try { Kovaaks.ApplySounds(sdir, Kovaaks.Read(Arg("--kovaaks") ?? Kovaaks.Detect()!), 1); Shutdown(0); } catch { Shutdown(1); }
            return;
        }
        // LockTune.exe --shapes crosshairsFolder --out list.txt   (no window; checks how crosshairs are read)
        if (Arg("--shapes") is string shapes)
        {
            System.IO.File.WriteAllLines(Arg("--out")!, System.Linq.Enumerable.Select(System.IO.Directory.GetFiles(shapes, "*.png"), f =>
            { try { return System.IO.Path.GetFileName(f) + "|" + Kovaaks.Shape(f, 1, (1, 1, 1)); } catch (Exception x) { return System.IO.Path.GetFileName(f) + "|ERROR " + x.GetType().Name; } }));
            Shutdown(0); return;
        }
        // LockTune.exe --migrate oldFolder --to newFolder   (no window; checks taking over Hero Painter's data)
        if (Arg("--migrate") is string mig) { Shutdown(HeroPainter.MainWindow.Migrate(mig, Arg("--to")!) == Arg("--to") ? 0 : 1); return; }
        if (First(Arg("--data"))) new MainWindow(Arg("--data"), Arg("--addons"), Arg("--user"), Arg("--kovaaks"), Arg("--trainer")).Show(); else Shutdown(0);
    }

    EventWaitHandle? _show; // exists for as long as the app runs
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

    /// <summary>One window for each settings folder, because two would both switch the screen. A second start brings the first window to the front.</summary>
    bool First(string? data)
    {
        try
        {
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, "LockTune." + (data == null ? "window" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(data).ToLowerInvariant())))), out bool first);
            if (!first) { AllowSetForegroundWindow(-1); _show.Set(); return false; }
            ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is not { } w) return;
                if (w.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(w);
                w.Activate();
            }), null, -1, false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or WaitHandleCannotBeOpenedException) { } // the other one runs as administrator
        return true;
    }
}
