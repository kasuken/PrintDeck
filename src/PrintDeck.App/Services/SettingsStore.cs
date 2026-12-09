using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrintDeck.Core;

namespace PrintDeck.Services;

/// <summary>
/// Saves the printer connection in %LOCALAPPDATA%\PrintDeck\settings.json.
/// The access code is encrypted with Windows DPAPI for the current user, so the file is useless on another account.
/// </summary>
public static class SettingsStore
{
    private sealed record Stored(string Host, string Serial, string ProtectedAccessCode);

    public static string Folder { get; } = App.IsDemo ? DemoMode.Folder : Environment.GetEnvironmentVariable("PRINTDECK_DATA_DIR") is { Length: > 0 } dir
        ? dir // lets tests and a portable setup keep data elsewhere
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrintDeck");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static PrinterConnection? Load()
    {
        if (App.IsDemo) return null;
        try
        {
            if (File.Exists(FilePath))
            {
                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath));
                if (stored is not null)
                {
                    var code = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                        Convert.FromBase64String(stored.ProtectedAccessCode), null, DataProtectionScope.CurrentUser));
                    return new PrinterConnection(stored.Host, code, stored.Serial);
                }
            }
        }
        catch
        {
            // Corrupt or from another user: fall through to the developer environment variables.
        }

        // Developer convenience: used only when nothing is saved yet.
        var host = Environment.GetEnvironmentVariable("BAMBU_IP");
        var access = Environment.GetEnvironmentVariable("BAMBU_ACCESS_CODE");
        return string.IsNullOrEmpty(host) || string.IsNullOrEmpty(access)
            ? null
            : new PrinterConnection(host, access, Environment.GetEnvironmentVariable("BAMBU_SERIAL") ?? "");
    }

    public static void Save(PrinterConnection connection)
    {
        if (App.IsDemo) throw new InvalidOperationException("Printer settings cannot be saved in demo mode.");
        Directory.CreateDirectory(Folder);
        var protectedCode = Convert.ToBase64String(ProtectedData.Protect(
            Encoding.UTF8.GetBytes(connection.AccessCode), null, DataProtectionScope.CurrentUser));
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new Stored(connection.Host, connection.Serial, protectedCode),
            new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void Forget()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }
}
