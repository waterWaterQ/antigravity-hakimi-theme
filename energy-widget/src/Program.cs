using System.IO;
using System.Text.Json;
using System.Windows;

namespace AntigravityEnergy;

public static class Program
{
    private const string PanelMutexName = @"Local\AntigravityEnergy.Panel.v1";

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--export-preview"))
        {
            var snap = QuotaSnapshot.Sample();
            var ctx = TranscriptContextReader.ReadLatest();
            if (!ctx.HasData) ctx = ContextSnapshot.Sample();

            string outDir = Path.Combine(AppSettings.Root, "previews");
            var appPreview = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            EnergyWindow.ExportPreviews(
                snap,
                ctx,
                Path.Combine(outDir, "compact.png"),
                Path.Combine(outDir, "details.png"));
            appPreview.Shutdown();
            return;
        }

        if (args.Contains("--probe"))
        {
            var snap = QuotaProbe.FetchAsync().GetAwaiter().GetResult();
            var ctx = TranscriptContextReader.ReadLatest();
            string outPath = Path.Combine(AppSettings.Root, "state", "probe.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, JsonSerializer.Serialize(new { snap, ctx, quotaError = snap.Error }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        using var mutex = new Mutex(true, PanelMutexName, out bool isFirst);
        if (!isFirst) return;

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            LogError(e.Exception);
            e.Handled = true;
        };

        // Existing --watch launchers also use this resident instance. It can
        // bind to a host that opens later without first showing the WPF window.
        var window = new EnergyWindow(AppSettings.Load());
        app.MainWindow = window;
        app.Startup += (_, _) => window.Start();
        app.Run();
        mutex.ReleaseMutex();
    }

    internal static void LogError(Exception exception)
    {
        try
        {
            string logDir = Path.Combine(AppSettings.Root, "state");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "errors.log"), $"{DateTime.Now:s} {exception}\n");
        }
        catch { }
    }
}
