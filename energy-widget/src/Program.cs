using System.Diagnostics;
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

        int hostArg = Array.IndexOf(args, "--host-pid");
        using var host = OpenHost(args, hostArg);
        if (host is null) return;

        using var mutex = new Mutex(false, PanelMutexName);
        try
        {
            var wait = hostArg >= 0 ? TimeSpan.FromSeconds(8) : TimeSpan.Zero;
            if (!mutex.WaitOne(wait)) return;
        }
        catch (AbandonedMutexException) { }
        try
        {
            if (!host.HasExited) RunAttached(host);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static Process? OpenHost(string[] args, int hostArg)
    {
        int pid;
        if (hostArg >= 0)
        {
            if (hostArg + 1 >= args.Length || !int.TryParse(args[hostArg + 1], out pid) || pid <= 0) return null;
        }
        else
        {
            var hwnd = Native.FindHost(Native.GetForegroundWindow(), IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return null;
            Native.GetWindowThreadProcessId(hwnd, out uint ownerPid);
            pid = (int)ownerPid;
        }

        Process? host = null;
        try
        {
            host = Process.GetProcessById(pid);
            if (!host.HasExited && string.Equals(host.ProcessName, "Antigravity", StringComparison.OrdinalIgnoreCase))
                return host;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        host?.Dispose();
        return null;
    }

    private static void RunAttached(Process host)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            LogError(e.Exception);
            e.Handled = true;
        };

        var window = new EnergyWindow(AppSettings.Load()) { BoundHostPid = (uint)host.Id };
        app.MainWindow = window;

        void HostExited(object? sender, EventArgs e) =>
            app.Dispatcher.BeginInvoke(new Action(app.Shutdown));

        host.Exited += HostExited;
        try
        {
            host.EnableRaisingEvents = true;
        }
        catch (InvalidOperationException) when (host.HasExited)
        {
            return;
        }
        app.Startup += (_, _) =>
        {
            if (host.HasExited) app.Shutdown();
            else window.Start();
        };
        try
        {
            app.Run();
        }
        finally
        {
            window.StopQuotaRefresh();
            host.Exited -= HostExited;
        }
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
