using System.IO;
using AutoDuck.Audio;
using AutoDuck.Models;
using WinForms = System.Windows.Forms;

namespace AutoDuck;

internal static class Program
{
    private const string MutexName = "Global\\OnryoJidoChoseiKun_SingleInstance_Mutex";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--probe", StringComparison.OrdinalIgnoreCase)))
        {
            RunProbeAsync().GetAwaiter().GetResult();
            return;
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            WinForms.MessageBox.Show(
                "音量自動調整くんはすでに起動しています。タスクトレイを確認してください。",
                "音量自動調整くん",
                WinForms.MessageBoxButtons.OK,
                WinForms.MessageBoxIcon.Information);
            return;
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private static async Task RunProbeAsync()
    {
        using var audio = new AudioSessionService();
        var media = new MediaControlService();

        var lines = new List<string> { "=== OnryoJidoChoseiKun Probe ===" };
        var sessions = audio.GetSessions();
        lines.Add($"Audio sessions: {sessions.Count}");
        foreach (var s in sessions)
        {
            lines.Add($"  PID={s.ProcessId} Proc={s.ProcessName} Active={s.IsActive} Peak={s.PeakValue:F4} Vol={s.MasterVolume:F2} Sys={s.IsSystemSounds}");
        }

        var mediaList = await media.DescribeSessionsAsync();
        lines.Add($"SMTC sessions: {mediaList.Count}");
        foreach (var m in mediaList)
        {
            lines.Add($"  {m}");
        }

        var outPath = Path.Combine(ConfigStore.AppDataDirectory, "probe.txt");
        Directory.CreateDirectory(ConfigStore.AppDataDirectory);
        File.WriteAllLines(outPath, lines);
    }
}
