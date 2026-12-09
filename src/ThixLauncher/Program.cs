using Avalonia;
using Avalonia.Controls;
using ThixLauncher.Core.Infrastructure;

namespace ThixLauncher;

internal static class Program
{
    /// <summary>
    /// One program for everything (App decides): the launcher and - on Windows - its setup.
    /// The application ends through "Beenden" (tray / menu bar, ⌘Q) – when its window closes only with "Anwendung ins Tray minimieren"
    /// turned off (DESK-06, TrayBehavior).
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // The writer of a hang dump, started by the launcher that hangs (ProblemReports.WriteDump): nothing else runs.
        if (args is [ProblemReports.DumpArgument, .. var dump])
        {
            return ProblemReports.WriteDumpOf(dump);
        }

        // First of all: no error ends ThixLauncher without a report (and on Windows a message box).
        var isSnapshot = args.Contains(Snapshot.Argument);
        ProblemReports.Install(showMessageBox: !args.Contains(SelfTest.Argument) && !isSnapshot);

        // The self test and the snapshots work in a fresh folder of their own (before anything reads the data folder).
        if (args.Contains(SelfTest.Argument) || isSnapshot)
        {
            Environment.SetEnvironmentVariable(AppPaths.DataDirectoryVariable,
                Path.Combine(Path.GetTempPath(), isSnapshot ? "thixlauncher-snapshot" : "thixlauncher-self-test", Guid.NewGuid().ToString("N")));
        }

        // The snapshots draw the windows headless: no screen, no tray, no single-instance check, no network.
        if (isSnapshot)
        {
            return Snapshot.Run(args);
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // "Anwendung ins Tray minimieren" on: it starts in the menu bar only, the Dock shows it while its window is open (TrayBehavior)
            .With(new MacOSPlatformOptions { ShowInDock = !Core.Business.SettingsService.Get().MinimizeToTray })
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .LogToTrace();
}
