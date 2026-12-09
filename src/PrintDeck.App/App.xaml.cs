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

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cli = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(cli, "--snapshot");
        if (i >= 0 && i + 1 < cli.Length) SnapshotFolder = cli[i + 1];

        _window = new MainWindow();
        Ui.MainWindow = _window;
        _window.Activate();
    }
}
