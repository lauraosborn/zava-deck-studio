using System.Text.Json;

namespace ZavaDeckStudio.Services;

/// <summary>
/// Where Zava Deck Studio keeps things. App state lives under %LOCALAPPDATA%\ZavaDeckStudio; the Zava
/// templates and the decks you build live alongside the app so they are easy to open and show.
/// Nothing is written to a network location and nothing is uploaded.
///
/// Models and the compiled model cache are shared by every Zava Live Build app on this device
/// (%LOCALAPPDATA%\ZavaLiveBuild), so a model is downloaded and prepared once per device.
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Ensure(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZavaDeckStudio"));

    public static string SharedRoot { get; } = Ensure(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZavaLiveBuild"));

    public static string Models { get; } = Ensure(Path.Combine(SharedRoot, "models"));
    public static string OpenVinoCache { get; } = Ensure(Path.Combine(SharedRoot, "ov-cache"));
    public static string CompiledModelsList { get; } = Path.Combine(SharedRoot, "compiled-models.json");
    public static string Telemetry { get; } = Ensure(Path.Combine(Root, "telemetry"));
    public static string Logs { get; } = Ensure(Path.Combine(Root, "logs"));
    public static string Thumbnails { get; } = Ensure(Path.Combine(Root, "thumbnails"));
    public static string UserReplay { get; } = Path.Combine(Root, "replay.json");
    public static string SettingsFile { get; } = Path.Combine(Root, "settings.json");
    public static string WarmupReport { get; } = Path.Combine(Root, "warmup.json");

    /// <summary>The app folder: the repository root when run from source, otherwise the install folder.</summary>
    public static string AppFolder { get; } = FindAppFolder();

    /// <summary>The pre-loaded Zava templates (real .pptx files you can open in PowerPoint).</summary>
    public static string Templates { get; } = Path.Combine(AppFolder, "Templates");

    /// <summary>Templates you upload. Copies live here, next to the Zava templates; your originals are never changed.</summary>
    public static string MyTemplates { get; } = Path.Combine(Templates, "My templates");

    /// <summary>Decks built by the app. Kept on this device, outside any cloud-synced folder.</summary>
    public static string Decks { get; } = Ensure(Path.Combine(AppFolder, "Decks"));

    /// <summary>Recorded on-device outputs shipped with the app for the labelled replay safety net.</summary>
    public static string BundledReplay { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "replay.json");

    /// <summary>Model cache used by the Foundry Local CLI. Reused via hard links so nothing is downloaded twice.</summary>
    public static string FoundryCliCache { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".foundry", "cache", "models");

    private static string FindAppFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ZavaDeckStudio.sln")) || Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}

public static class AppLog
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(AppPaths.Logs, $"app_{DateTime.Now:yyyyMMdd}.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never break the demo.
        }
    }
}

/// <summary>Shared by every Zava Live Build app: which NPU models already have a compiled blob.</summary>
public sealed class SharedModelSettings
{
    public List<string> NpuCompiledModels { get; set; } = new();

    private static SharedModelSettings? _current;
    public static SharedModelSettings Current => _current ??= Json.Load<SharedModelSettings>(AppPaths.CompiledModelsList);

    public void Save() => Json.Save(AppPaths.CompiledModelsList, this);
}

/// <summary>This app's own preferences.</summary>
public sealed class UserSettings
{
    /// <summary>Models the presenter explicitly allowed to run on the GPU and asked us to remember.</summary>
    public List<string> RememberedGpuConsent { get; set; } = new();

    /// <summary>The model chosen in the details drawer (empty = the configured primary).</summary>
    public string PreferredModel { get; set; } = "";

    public string LastTemplate { get; set; } = "";

    /// <summary>Speed each model reached in its last live build on this PC, used for early time estimates.</summary>
    public Dictionary<string, double> TypicalTokensPerSecond { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static UserSettings? _current;
    public static UserSettings Current => _current ??= Json.Load<UserSettings>(AppPaths.SettingsFile);

    public void Save() => Json.Save(AppPaths.SettingsFile, this);
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not read {path}: {ex.Message}");
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not save {path}: {ex.Message}");
        }
    }
}
