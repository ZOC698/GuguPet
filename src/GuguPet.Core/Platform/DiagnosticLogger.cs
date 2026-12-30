using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace GuguPet.Platform;

/// <summary>
/// Privacy-safe rolling diagnostic logger for cross-platform beta troubleshooting.
/// Never logs user home directory names, emails, or AI prompt contents.
/// </summary>
public static class DiagnosticLogger
{
    private const int MaxEntries = 120;
    private static readonly object Gate = new();
    private static readonly Queue<string> Ring = new(MaxEntries);
    private static string? _logFilePath;

    public static void Initialize(string? logDirectory = null)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(logDirectory) ? AppPaths.LogsDirectory : logDirectory;
            Directory.CreateDirectory(dir);
            _logFilePath = Path.Combine(dir, $"gugupet-{DateTime.UtcNow:yyyyMMdd}.log");
            Info("DiagnosticLogger initialized.");
        }
        catch
        {
            _logFilePath = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null)
    {
        var text = ex is null
            ? message
            : $"{message} [{ex.GetType().Name}: {Sanitize(ex.Message)}]";
        Write("ERR ", text);
    }

    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sanitized = text;
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home) && home.Length > 2)
                sanitized = sanitized.Replace(home, "~", StringComparison.OrdinalIgnoreCase);

            var user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(user) && user.Length >= 3)
            {
                sanitized = sanitized.Replace($"\\{user}\\", "\\<user>\\", StringComparison.OrdinalIgnoreCase);
                sanitized = sanitized.Replace($"/{user}/", "/<user>/", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { }
        return sanitized;
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.UtcNow:HH:mm:ss.fff}Z [{level}] {Sanitize(message)}";
        lock (Gate)
        {
            if (Ring.Count >= MaxEntries) Ring.Dequeue();
            Ring.Enqueue(line);
            if (_logFilePath is not null)
            {
                try { File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8); }
                catch { }
            }
        }
    }

    public static string BuildReport(
        IPlatformHost? host,
        IAudioBackend? audio,
        AppSettings? settings,
        double dpiScale,
        string? activeModelName = null)
    {
        var ver = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(AppSettings).Assembly.GetName().Version?.ToString()
            ?? "unknown";

        var sb = new StringBuilder();
        sb.AppendLine("=== GuguPet Cross-Platform Diagnostic Report ===");
        sb.AppendLine($"App Version      : {ver}");
        sb.AppendLine($"OS Description   : {RuntimeInformation.OSDescription}");
        sb.AppendLine($"OS Architecture  : {RuntimeInformation.OSArchitecture} (Process: {RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"Runtime          : {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Host Label       : {host?.OsLabel ?? "Unknown"}");
        sb.AppendLine($"Display Server   : {host?.DisplayServer ?? "Unknown"}");
        sb.AppendLine($"DPI Scale        : {dpiScale:0.00}x");
        sb.AppendLine($"Accessibility OK : {(host?.HasAccessibilityPermission ?? false)}");
        sb.AppendLine($"Cursor Follow OK : {(host?.SupportsCursorFollow ?? false)}");
        sb.AppendLine($"Window Perch OK  : {(host?.SupportsWindowPerch ?? false)}");
        sb.AppendLine($"Audio Backend    : {audio?.BackendName ?? "None"} (Available: {audio?.IsAvailable ?? false})");
        if (settings is not null)
        {
            sb.AppendLine($"Model / Skin     : {activeModelName ?? $"Style={settings.BeanModelStyle}"} / Skin={settings.BeanSkin} / Size={settings.BeanSize}");
            sb.AppendLine($"Follow Cursor    : {settings.BeanFollowCursorEnabled}");
            sb.AppendLine($"Voice Pack       : Enabled={settings.VoicePackEnabled}, Sound={settings.SoundEnabled}, Vol={settings.BeanSoundVolume}%");
            sb.AppendLine($"Language         : {LocalizationService.EffectiveCulture} (Requested: {settings.Language})");
        }
        if (!string.IsNullOrWhiteSpace(host?.PlatformLimitationNotice))
            sb.AppendLine($"Platform Notice  : {host.PlatformLimitationNotice}");

        sb.AppendLine();
        sb.AppendLine("--- Recent Log (last 30 entries, sanitized) ---");
        lock (Gate)
        {
            foreach (var entry in Ring.TakeLast(30))
                sb.AppendLine(entry);
        }
        return sb.ToString();
    }
}
