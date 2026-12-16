using System.Text.Json;

namespace OptiScalerUpdater;

internal static class RunnerDirectoryValidator
{
    private static readonly string[] FileIdentifiers =
    [
        "launch.ps1",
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
        if (IsValidBinDirectory(fullPath))
        {
            return fullPath;
        }

        var binDirectory = Path.Combine(fullPath, "bin");
        return IsValidBinDirectory(binDirectory) ? binDirectory : null;
    }

    internal static string? FindInitialDirectory(string executableDirectory, string? savedDirectory)
    {
        var executablePath = Path.GetFullPath(executableDirectory);
        if (IsValidBinDirectory(executablePath))
        {
            return executablePath;
        }

        var siblingBin = Path.Combine(executablePath, "bin");
        if (IsValidBinDirectory(siblingBin))
        {
            return siblingBin;
        }

        return string.IsNullOrWhiteSpace(savedDirectory)
            ? null
            : ResolveSelection(savedDirectory);
    }

    internal static bool IsValidBinDirectory(string directory) =>
        string.Equals(
            Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))),
            "bin",
            StringComparison.OrdinalIgnoreCase) &&
        GetIdentifiers(directory).Count > 0;

    internal static string GetValidationError(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return "The selected directory is unavailable. Choose the runner bin folder or its parent game folder.";
        }

        return "No valid runner bin folder was found. Select a bin directory containing at least one of " +
               "a runner executable, launch.ps1, configure.ps1, fsr, or D3D12, or choose its parent game folder.";
    }
}

internal sealed class UpdaterSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string? InstallationDirectory { get; set; }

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
