using System.Net;
using PrintDeck.Core;
using PrintDeck.Core.Discovery;

internal static class AnnouncementChecks
{
    public static void Run(Action<bool, string> check)
    {
        var printer = new PrinterConnection("192.168.1.42", "unused", "00M00A000000000");

        check(PrinterAnnouncement.ModelCodeFor("Bambu Lab A1 mini") == "N1" && PrinterAnnouncement.ModelCodeFor("A1") == "N2S"
            && PrinterAnnouncement.ModelCodeFor("Bambu Lab P1S") == "C12" && PrinterAnnouncement.ModelCodeFor("Unknown") is null,
            "Announcement model codes match Bambu's codes, and unknown models get none");

        var built = PrinterAnnouncement.Build(printer, "N1", "A1 mini", "01.09.00.00", "-43");
        check(PrinterAnnouncement.Matches(built, printer) && PrinterAnnouncement.Header(built, "DevModel.bambu.com") == "N1"
            && built.EndsWith("\r\n\r\n", StringComparison.Ordinal),
            "Built announcement carries the printer's serial, address and model");

        check(!PrinterAnnouncement.Matches(built, printer with { Host = "192.168.1.43" }),
            "A saved announcement is not reused after the printer's address changes");

        var updated = PrinterAnnouncement.WithSignal(built, "-61");
        check(PrinterAnnouncement.Header(updated, "DevSignal.bambu.com") == "-61" && PrinterAnnouncement.Matches(updated, printer),
            "Repeated announcement carries the current Wi-Fi signal");

        var targets = StudioAnnouncer.Targets(printer.Host).ToList();
        check(targets.Contains(IPAddress.Loopback) && targets.All(t => t.Equals(IPAddress.Loopback) || IsLocal(t)),
            "Announcements go only to this PC's own addresses");
    }

    private static bool IsLocal(IPAddress address) =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Any(u => u.Address.Equals(address));
}
