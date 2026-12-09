using Microsoft.UI.Xaml;
using PrintDeck.Services;

namespace PrintDeck;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            PrinterService.Instance.AddLog("warn", $"Unexpected error: {e.Exception.Message}");
            e.Handled = true;
        };
    }

    /// <summary>Set by "--snapshot &lt;folder&gt;": render every page to PNG and exit (used to check the UI).</summary>
    public static string? SnapshotFolder { get; private set; }
    public static bool IsDemo { get; private set; }
    public static bool SnapshotDark { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cli = Environment.GetCommandLineArgs();
        IsDemo = cli.Contains("--demo");
        var i = Array.IndexOf(cli, "--snapshot");
        if (i >= 0 && i + 1 < cli.Length) SnapshotFolder = cli[i + 1];
        var themeIndex = Array.IndexOf(cli, "--snapshot-theme");
        SnapshotDark = themeIndex >= 0 && themeIndex + 1 < cli.Length
            ? cli[themeIndex + 1].Equals("dark", StringComparison.OrdinalIgnoreCase)
            : Environment.GetEnvironmentVariable("PRINTDECK_SNAPSHOT_THEME") == "Dark";
        if (IsDemo) DemoMode.Initialize();

        _window = new MainWindow();
        _window.Closed += (_, _) => DemoMode.Cleanup();
        Ui.MainWindow = _window;
        _window.Activate();
    }
}
