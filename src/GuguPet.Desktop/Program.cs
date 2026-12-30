using Avalonia;
using GuguPet.Desktop.Platform;
using GuguPet.Platform;

namespace GuguPet.Desktop;

internal static class Program
{
    public static bool IsGuiSmokeTest { get; private set; }
    public static string? PanelQaPath { get; private set; }
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static int Main(string[] args)
    {
        bool selfTest = false;
        string? renderQaPath = null;
        bool guiSmoke = false;

        foreach (var arg in args)
        {
            if (arg.Equals("--self-test", StringComparison.OrdinalIgnoreCase))
                selfTest = true;
            else if (arg.Equals("--gui-smoke-test", StringComparison.OrdinalIgnoreCase))
                guiSmoke = true;
            else if (arg.StartsWith("--render-qa=", StringComparison.OrdinalIgnoreCase))
                renderQaPath = arg["--render-qa=".Length..].Trim('"');
            else if (arg.StartsWith("--panel-qa=", StringComparison.OrdinalIgnoreCase))
                PanelQaPath = arg["--panel-qa=".Length..].Trim('"');
        }

        DiagnosticLogger.Initialize();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            DiagnosticLogger.Error("Unhandled AppDomain exception", e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            DiagnosticLogger.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        if (selfTest || !string.IsNullOrWhiteSpace(renderQaPath))
        {
            using var host = PlatformHostFactory.Create();
            Console.WriteLine($"PLATFORM_PROBE={PlatformHostFactory.RunPlatformProbe(host)}");
            var res = SelfTestRunner.Run(host, renderQaPath);
            foreach (var line in res.Checks)
                Console.WriteLine(line);
            if (!string.IsNullOrWhiteSpace(res.QaImagePath) && !string.IsNullOrWhiteSpace(renderQaPath))
                Console.WriteLine($"QA_IMAGE={res.QaImagePath}");
            if (!res.Passed)
                return 1;
            if (!guiSmoke)
                return 0;
        }

        IsGuiSmokeTest = guiSmoke;

        if (!guiSmoke)
        {
            try
            {
                _singleInstanceMutex = new Mutex(true, "GuguPet.Desktop.SingleInstance.v1", out bool createdNew);
                if (!createdNew)
                {
                    DiagnosticLogger.Info("Another GuguPet Desktop instance is already running; exiting.");
                    return 0;
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Warn($"Single-instance mutex skipped: {ex.Message}");
            }
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Error("Fatal startup error", ex);
            Console.Error.WriteLine($"FATAL: {ex.GetType().Name}: {DiagnosticLogger.Sanitize(ex.Message)}");
            return 1;
        }
        finally
        {
            try { _singleInstanceMutex?.Dispose(); } catch { }
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        if (OperatingSystem.IsMacOS())
        {
            // Run as a clean desktop-pet agent without stealing Dock focus unnecessarily.
            builder = builder.With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = false });
        }

        return builder;
    }
}
