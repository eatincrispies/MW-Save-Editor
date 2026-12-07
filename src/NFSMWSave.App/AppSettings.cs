using Microsoft.Win32;
using NFSMWSave.Core;

namespace NFSMWSave.App;

internal static class AppSettings
{
    private const string GameFolderKey = "GameFolder";
    private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NFSMW Save Editor", "settings.txt");
    private static readonly string[] InstallKeys =
    [
        @"SOFTWARE\WOW6432Node\EA GAMES\Need for Speed Most Wanted",
        @"SOFTWARE\EA GAMES\Need for Speed Most Wanted",
    ];

    public static string? GameFolder
    {
        get => Read().GetValueOrDefault(GameFolderKey);
        set
        {
            var values = Read();
            if (string.IsNullOrEmpty(value))
            {
                values.Remove(GameFolderKey);
            }
            else
            {
                values[GameFolderKey] = value;
            }
            Write(values);
        }
    }

    public static string? FindInstalledGame()
    {
        foreach (var key in InstallKeys)
        {
            try
            {
                using var install = Registry.LocalMachine.OpenSubKey(key);
                if (install?.GetValue("Install Dir") is string folder && GameInstall.IsGameFolder(folder))
                {
                    return folder;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return null;
    }

    private static Dictionary<string, string> Read()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath))
            {
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var split = line.IndexOf('=');
                    if (split > 0)
                    {
                        values[line[..split].Trim()] = line[(split + 1)..].Trim();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return values;
    }

    private static void Write(Dictionary<string, string> values)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath, values.Select(v => $"{v.Key}={v.Value}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
