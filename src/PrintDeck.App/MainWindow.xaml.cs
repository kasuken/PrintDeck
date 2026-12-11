using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PrintDeck.Core.Mqtt;
using PrintDeck.Pages;
using PrintDeck.Services;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace PrintDeck;

public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["dashboard"] = typeof(DashboardPage),
        ["files"] = typeof(FilesPage),
        ["planner"] = typeof(PlannerPage),
        ["filament"] = typeof(FilamentPage),
        ["maintenance"] = typeof(MaintenancePage),
        ["health"] = typeof(HealthPage),
        ["diagnostics"] = typeof(DiagnosticsPage),
        ["settings"] = typeof(SettingsPage),
    };

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 940));
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "PrintDeck.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        PrinterService.Instance.LinkChanged += s => DispatcherQueue.TryEnqueue(() => ShowLink(s));
        ShowLink(PrinterService.Instance.Link);

        var saved = SettingsStore.Load();
        if (App.IsDemo)
        {
            Navigate("dashboard");
        }
        else if (saved is null)
        {
            Navigate("settings");
        }
        else
        {
            Navigate("dashboard");
            _ = ConnectSavedAsync(saved);
        }

        if (App.SnapshotFolder is not null) _ = RunSnapshotsAsync(App.SnapshotFolder);
    }

    public void Navigate(string tag)
    {
        if (!Pages.TryGetValue(tag, out var page)) return;
        Nav.SelectedItem = tag == "settings"
            ? Nav.SettingsItem
            : Nav.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == tag);
        if (ContentFrame.CurrentSourcePageType != page) NavigateFrame(page);
    }

    private void NavigateFrame(Type page)
    {
        if (App.SnapshotFolder is null) ContentFrame.Navigate(page);
        else ContentFrame.Navigate(page, null, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());
    }

    private static async Task ConnectSavedAsync(Core.PrinterConnection saved)
    {
        try
        {
            await PrinterService.Instance.ConnectAsync(saved);
        }
        catch (Exception ex)
        {
            PrinterService.Instance.AddLog("warn", ex.Message);
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        if (tag is not null && Pages.TryGetValue(tag, out var page) && ContentFrame.CurrentSourcePageType != page)
            NavigateFrame(page);
    }

    private void ShowLink(MqttLinkStatus s)
    {
        if (App.IsDemo)
        {
            LinkText.Text = "Demo printer + workshop / simulated telemetry / no connection";
            return;
        }
        LinkText.Text = s.State switch
        {
            MqttLinkState.Connected => $"Connected to {PrinterService.Instance.Connection?.Host}",
            MqttLinkState.Connecting => "Connecting…",
            MqttLinkState.Refused => "Printer refused the connection",
            MqttLinkState.AuthFailed => "Access code rejected",
            MqttLinkState.Error => "Can't reach the printer",
            _ => PrinterService.Instance.Connection is null ? "Not set up" : "Disconnected",
        };
        var key = s.State switch
        {
            MqttLinkState.Connected => "SystemFillColorSuccessBrush",
            MqttLinkState.Connecting => "SystemFillColorCautionBrush",
            MqttLinkState.Disconnected => "SystemFillColorNeutralBrush",
            _ => "SystemFillColorCriticalBrush",
        };
        LinkDot.Fill = (Brush)Application.Current.Resources[key];
        ToolTipService.SetToolTip(LinkText, s.Message);
    }

    /// <summary>Renders each page to a PNG so the layout can be reviewed without a screen, then exits.</summary>
    private async Task RunSnapshotsAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var dark = App.SnapshotDark;
        RootGrid.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        // Mica is not captured by RenderTargetBitmap, so give the snapshots a solid window colour.
        RootGrid.Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
        await Task.Delay(TimeSpan.FromSeconds(10));
        foreach (var tag in new[] { "dashboard", "planner", "filament", "maintenance", "files", "health", "diagnostics", "settings" })
        {
            Navigate(tag);
            await Task.Delay(TimeSpan.FromSeconds(tag switch { "dashboard" or "files" => 9, "diagnostics" => 50, _ => 4 }));
            await SaveAsync(Path.Combine(folder, $"{tag}.png"));
        }
        DemoMode.Cleanup();
        Application.Current.Exit();
    }

    private async Task SaveAsync(string path)
    {
        RootGrid.UpdateLayout();
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(RootGrid); // the first pass can return the previous frame of a background window
        await Task.Delay(500);
        RootGrid.UpdateLayout();
        rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(RootGrid);
        var pixels = await rtb.GetPixelsAsync();
        var file = await (await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)))
            .CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
        using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var scale = RootGrid.XamlRoot.RasterizationScale;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96 * scale, 96 * scale, pixels.ToArray());
        await encoder.FlushAsync();
    }
}
