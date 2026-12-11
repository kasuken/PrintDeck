using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core;
using PrintDeck.Core.Diagnostics;
using PrintDeck.Core.Mqtt;
using PrintDeck.Services;

namespace PrintDeck.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly PrinterService _printer = PrinterService.Instance;

    private bool _loadingAnnounce;

    public SettingsPage() => InitializeComponent();

    private void OnAnnounceToggled(object sender, RoutedEventArgs e)
    {
        if (_loadingAnnounce) return; // Toggled also fires when the page sets IsOn
        SettingsStore.HelpStudioFindPrinter = AnnounceSwitch.IsOn;
        _printer.AddLog("info", AnnounceSwitch.IsOn
            ? "Passing the printer's announcement to Bambu Studio on this PC"
            : "Stopped passing the printer's announcement to Bambu Studio");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (App.IsDemo)
        {
            SaveButton.IsEnabled = DetectButton.IsEnabled = false;
            ForgetButton.Visibility = Visibility.Collapsed;
            // Demo mode never connects, so nothing is announced; show the default state, read-only.
            _loadingAnnounce = true;
            AnnounceSwitch.IsOn = true;
            AnnounceSwitch.IsEnabled = false;
            _loadingAnnounce = false;
            Show("Demo mode", "Printer connections are disabled. Workshop changes are temporary and are removed when you close this demo.", InfoBarSeverity.Informational);
            return;
        }
        var c = _printer.Connection ?? SettingsStore.Load();
        HostBox.Text = c?.Host ?? "";
        CodeBox.Password = c?.AccessCode ?? "";
        SerialBox.Text = c?.Serial ?? "";
        ForgetButton.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;
        _loadingAnnounce = true;
        AnnounceSwitch.IsOn = SettingsStore.HelpStudioFindPrinter;
        _loadingAnnounce = false;
        if (c is null)
            Show("Welcome to PrintDeck", "Enter your printer's IP address and access code to get started.", InfoBarSeverity.Informational);
    }

    private async void OnDetect(object sender, RoutedEventArgs e)
    {
        if (App.IsDemo) return;
        var host = HostBox.Text.Trim();
        if (host.Length == 0) { Show("Enter the IP address first", "", InfoBarSeverity.Warning); return; }
        try
        {
            SerialBox.Text = await PrinterDiagnostics.ReadSerialFromCertificateAsync(host) ?? "";
            Show("Found the printer", $"Serial number {SerialBox.Text}.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            Show("Couldn't reach the printer", $"{ex.Message} Check the IP address and that the printer is on.", InfoBarSeverity.Error);
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        var code = CodeBox.Password.Trim();
        if (host.Length == 0 || code.Length == 0)
        {
            Show("IP address and access code are both needed", "", InfoBarSeverity.Warning);
            return;
        }

        SaveButton.IsEnabled = false;
        SaveRing.IsActive = true;
        SaveRing.Visibility = Visibility.Visible;
        try
        {
            await _printer.ConnectAsync(new PrinterConnection(host, code, SerialBox.Text.Trim()));
            for (var i = 0; i < 20 && _printer.Link.State == MqttLinkState.Connecting; i++) await Task.Delay(250);

            var link = _printer.Link;
            SerialBox.Text = _printer.Connection?.Serial ?? SerialBox.Text;
            if (link.State == MqttLinkState.Connected)
            {
                SettingsStore.Save(_printer.Connection!);
                ForgetButton.Visibility = Visibility.Visible;
                Show("Connected and saved", "PrintDeck connects to this printer automatically from now on.", InfoBarSeverity.Success);
            }
            else
            {
                Show(link.State == MqttLinkState.AuthFailed ? "The access code was rejected" : "Couldn't connect",
                    $"{link.Message} Nothing was saved. Diagnostics can show which part fails.", InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            Show("Couldn't connect", $"{ex.Message} Nothing was saved.", InfoBarSeverity.Error);
        }
        finally
        {
            SaveButton.IsEnabled = true;
            SaveRing.IsActive = false;
            SaveRing.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnForget(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync("Forget this printer?", "PrintDeck disconnects and deletes the saved IP address and access code.", "Forget", destructive: true))
            return;
        await _printer.DisconnectAsync();
        SettingsStore.Forget();
        HostBox.Text = CodeBox.Password = SerialBox.Text = "";
        ForgetButton.Visibility = Visibility.Collapsed;
        Show("Printer forgotten", "Enter an IP address and access code to connect again.", InfoBarSeverity.Informational);
    }

    private void Show(string title, string message, InfoBarSeverity severity)
    {
        Feedback.Title = title;
        Feedback.Message = message;
        Feedback.Severity = severity;
        Feedback.IsOpen = true;
    }
}
