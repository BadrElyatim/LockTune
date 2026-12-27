using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HeroPainter;

/// <summary>Starts and stops the private trainers (aim, Rem routes). They are a separate download, so the cards only show when they are on this PC.</summary>
public partial class MainWindow
{
    string? _trainer; // its folder
    DispatcherTimer? _trainerTimer;
    Process? _trainerStart; // the start script, for as long as the trainer runs
    bool _rem;              // the one that runs is Rem routes, not the aim trainer
    bool _trainerOn;        // Deadlock opened with the trainer
    bool _trainerWaiting;   // started here, Deadlock isn't open yet

    static string TrainerGame => _testRun ? "locktune_testgame" : "deadlock"; // a test run never closes the real game

    static string? FindTrainer() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
        .Select(d => Path.Combine(d.Name, "DeadlockAimMap")).FirstOrDefault(d => File.Exists(Path.Combine(d, "start_quiet.cmd")));

    void SetUpTrainer(string? folder)
    {
        _trainer = folder ?? (_testRun ? null : FindTrainer());
        TrainerCard.Visibility = _trainer != null ? Visibility.Visible : Visibility.Collapsed;
        if (_trainer == null) return;
        RemCard.Visibility = File.Exists(Path.Combine(_trainer, "start_rem_quiet.cmd")) ? Visibility.Visible : Visibility.Collapsed;
        _trainerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _trainerTimer.Tick += (_, _) => RefreshTrainer();
        _trainerTimer.Start(); RefreshTrainer();
    }

    /// <summary>Only the server from the trainer's own folder, never another one with the same name.</summary>
    Process[] TrainerServer() => Process.GetProcessesByName("deadworks").Where(p =>
    {
        try { return p.MainModule?.FileName?.StartsWith(_trainer + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; }
    }).ToArray();

    void RefreshTrainer()
    {
        bool game = Process.GetProcessesByName(TrainerGame).Length > 0, server = TrainerServer().Length > 0;
        // Started before this window, or by its .bat file: the plugin in the server folder tells which one it is.
        if (server && _trainerStart == null) _rem = File.Exists(Path.Combine(_trainer!, @"server\game\bin\win64\managed\plugins\RemRoutes.dll"));
        string name = _rem ? "Rem routes" : "Aim trainer";
        if (_trainerWaiting && game) { _trainerWaiting = false; _trainerOn = true; Say(_rem ? "Rem routes is on. Type /help in the game chat for lanes and time. Close Deadlock before you play a real match." : "Aim trainer is on. Close Deadlock before you play a real match, because its HUD is off."); }
        if (_trainerStart is { HasExited: true } p)
        {
            if (_trainerWaiting) Say(p.ExitCode switch { 1 => "Deadlock was updated and the trainer couldn't refresh its copy.", 2 => "Deadlock is already open. Close it, then start the trainer.", _ => name + " stopped before Deadlock opened. A game update may have broken it." });
            p.Dispose(); _trainerStart = null; _trainerWaiting = false;
        }
        bool on = server || _trainerStart != null;
        if (_trainerOn && !on) { _trainerOn = false; Say(_rem ? "Rem routes closed." : "Aim trainer closed. Deadlock starts with its normal HUD next time."); }
        Card(TrainerButton, TrainerText, false, "Start aim trainer", "Voltaic and Viscose scenarios in a private Deadlock match.");
        Card(RemButton, RemText, true, "Start Rem routes", "Break boxes and do sinners as Rem on the real map, against the clock.");

        void Card(Button button, TextBlock text, bool rem, string start, string about)
        {
            bool mine = on && _rem == rem;
            button.Content = mine ? "Stop trainer and close Deadlock" : start;
            button.IsEnabled = !_trainerWaiting && (mine || !on); // while Deadlock is on its way, stopping would leave it open without a trainer
            text.Text = !mine ? about : _trainerWaiting ? "Starting. Deadlock opens by itself in about 30 seconds." : "Running.";
        }
    }

    void Trainer_Click(object s, RoutedEventArgs e) => StartOrStop(false);
    void Rem_Click(object s, RoutedEventArgs e) => StartOrStop(true);

    void StartOrStop(bool rem)
    {
        try
        {
            var server = TrainerServer();
            if (server.Length > 0 || _trainerStart != null)
            {
                _trainerWaiting = _trainerOn = false;
                foreach (var g in Process.GetProcessesByName(TrainerGame)) g.CloseMainWindow();
                foreach (var x in server) x.Kill();
                Say(_rem ? "Rem routes stopped." : "Aim trainer stopped.");
            }
            else if (Process.GetProcessesByName(TrainerGame).Length > 0) { Say("Close Deadlock first, then start the trainer."); return; }
            else
            {
                _trainerStart = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"\"{Path.Combine(_trainer!, rem ? "start_rem_quiet.cmd" : "start_quiet.cmd")}\"\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _trainer! });
                _rem = rem; _trainerWaiting = true; Say(rem ? "Starting Rem routes…" : "Starting the aim trainer…");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Say("That didn't work: " + ex.Message); }
        RefreshTrainer();
    }
}
