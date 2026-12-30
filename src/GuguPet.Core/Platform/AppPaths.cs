using System.IO;

namespace GuguPet;

public static class AppPaths
{
    public static string DataDirectory { get; } = ResolveDataDirectory();

    public static string BridgeStatePath => Path.Combine(DataDirectory, "bridge-state.json");

    public static string UpdatesDirectory => Path.Combine(DataDirectory, "updates");

    public static string SoundsDirectory => Path.Combine(DataDirectory, "sounds");

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public static string CodexSessionsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".codex",
        "sessions");

    public static string AntigravityDataDirectory { get; } = ResolveAntigravityDataDirectory();

    private static string ResolveDataDirectory()
    {
        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "GuguPet");
        }

        if (OperatingSystem.IsLinux())
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
                return Path.Combine(xdg, "GuguPet");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".local", "share", "GuguPet");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GuguPet");
    }

    private static string ResolveAntigravityDataDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var standard = Path.Combine(home, ".gemini", "antigravity");
        if (Directory.Exists(standard))
            return standard;

        if (OperatingSystem.IsMacOS())
        {
            var macAlt = Path.Combine(home, "Library", "Application Support", "Antigravity");
            if (Directory.Exists(macAlt))
                return macAlt;
        }
        else if (OperatingSystem.IsLinux())
        {
            var xdgCfg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var linuxAlt = string.IsNullOrWhiteSpace(xdgCfg)
                ? Path.Combine(home, ".config", "Antigravity")
                : Path.Combine(xdgCfg, "Antigravity");
            if (Directory.Exists(linuxAlt))
                return linuxAlt;
        }

        return standard;
    }
}
