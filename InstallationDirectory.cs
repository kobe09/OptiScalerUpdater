using System.Text.Json;

namespace OptiScalerUpdater;

internal static class RunnerDirectoryValidator
{
    private static readonly string[] FileIdentifiers =
    [
        "larp.exe", "launch.ps1",
        "configure.ps1"
    ];

    private static readonly string[] DirectoryIdentifiers =
    [
        "fsr",
        "D3D12"
    ];

    internal static IReadOnlyList<string> GetIdentifiers(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var entries = Directory.EnumerateFileSystemEntries(directory).ToArray();
        var matches = new List<string>();
        matches.AddRange(FileIdentifiers.Where(name =>
            entries.Any(path =>
                string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(path))));
        matches.AddRange(DirectoryIdentifiers.Where(name =>
            entries.Any(path =>
                string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(path))));
        if (matches.Count == 0 && entries.Any(path =>
            File.Exists(path) &&
            string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Path.GetFileName(path), "OptiScaler-Updater.exe", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)))
        {
            matches.Add("possible runner executable");
        }
        return matches;
    }

    internal static string? ResolveSelection(string selectedDirectory)
    {
        var fullPath = Path.GetFullPath(selectedDirectory);
        if (IsValidBinDirectory(fullPath) && (GetIdentifiers(fullPath)[0] != "possible runner executable" || !IsValidBinDirectory(Path.Combine(fullPath, "bin"))))
        {
            return fullPath;
        }

        var binDirectory = Path.Combine(fullPath, "bin");
        return IsValidBinDirectory(binDirectory) ? binDirectory : null;
    }

    internal static string? FindInitialDirectory(string executableDirectory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(executableDirectory));
        var ids = GetIdentifiers(path);
        if (ids.Count > 0 && (ids[0] != "possible runner executable" ||
            Path.GetFileName(path).Equals("bin", StringComparison.OrdinalIgnoreCase))) return path;
        var bin = Path.Combine(path, "bin");
        return IsValidBinDirectory(bin) ? bin : null;
    }

    internal static bool IsValidBinDirectory(string directory) => GetIdentifiers(directory).Count > 0;

    internal static string GetValidationError(string directory) =>
        "Select a runner folder containing the game executable, launch.ps1, configure.ps1, fsr or D3D12.";
}
internal sealed class UpdaterSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public bool Unlocked { get; set; }

    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OptiScaler Updater",
        "settings.json");

    internal static UpdaterSettings Load(string? path = null)
    {
        var settingsPath = path ?? DefaultPath;
        if (!File.Exists(settingsPath))
        {
            return new UpdaterSettings();
        }

        return JsonSerializer.Deserialize<UpdaterSettings>(
                   File.ReadAllText(settingsPath), JsonOptions)
               ?? new UpdaterSettings();
    }

    internal void Save(string? path = null)
    {
        var settingsPath = path ?? DefaultPath;
        var directory = Path.GetDirectoryName(settingsPath)
            ?? throw new InvalidOperationException("The settings path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = settingsPath + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
            File.Move(temporaryPath, settingsPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
