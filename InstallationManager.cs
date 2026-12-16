using System.Diagnostics;
using System.ComponentModel;
using System.Text.Json;

namespace LarpOptiScalerUpdater;

internal sealed record UpdaterProgress(string Message, int Percentage);

internal sealed record InstalledInfo(bool Exists, string Description, bool IsRecognizedOptiScaler);

internal sealed class InstallationManager
{
    private const string BackupFolderName = "OptiScalerUpdaterBackups";
    private const string ManifestName = "manifest.json";
    private static readonly string[] ManagedFiles =
    [
        "dxgi.dll",
        "OptiScaler.dll",
        "OptiScaler.ini"
    ];

    private readonly ReleaseClient _releaseClient;

    internal InstallationManager(ReleaseClient releaseClient)
    {
        _releaseClient = releaseClient;
    }

    internal static string? ValidateInstallationDirectory(string directory)
    {
        return LarpDirectoryValidator.IsValidBinDirectory(directory)
            ? null
            : LarpDirectoryValidator.GetValidationError(directory);
    }

    internal static InstalledInfo GetInstalledInfo(string directory)
    {
        var dxgiPath = Path.Combine(directory, "dxgi.dll");
        if (!File.Exists(dxgiPath))
        {
            return new InstalledInfo(false, "Not installed", false);
        }

        var version = FileVersionInfo.GetVersionInfo(dxgiPath);
        var markers = new[]
        {
            version.ProductName,
            version.FileDescription,
            version.OriginalFilename
        };
        var recognized = markers.Any(value =>
            !string.IsNullOrWhiteSpace(value) &&
            value.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase));
        var versionText = !string.IsNullOrWhiteSpace(version.ProductVersion)
            ? version.ProductVersion
            : !string.IsNullOrWhiteSpace(version.FileVersion)
                ? version.FileVersion
                : "version unavailable";
        var label = recognized
            ? $"OptiScaler {versionText}"
            : $"dxgi.dll present ({versionText}; identity unverified)";
        return new InstalledInfo(true, label, recognized);
    }

    internal static string GetMfgPluginInfo(string directory)
    {
        var pluginPath = Path.Combine(directory, "OptiScaler", "plugins", "MFGUnlocker.asi");
        if (!File.Exists(pluginPath))
        {
            return "Not installed";
        }

        var version = FileVersionInfo.GetVersionInfo(pluginPath);
        var versionText = !string.IsNullOrWhiteSpace(version.ProductVersion)
            ? version.ProductVersion
            : !string.IsNullOrWhiteSpace(version.FileVersion)
                ? version.FileVersion
                : "version unavailable";
        return $"MFG Unlocker {versionText}";
    }

    internal static bool IsLarpRunning(string installationDirectory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationDirectory));
        var rootPrefix = root + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }

                string processName;
                try
                {
                    processName = process.ProcessName;
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                catch (Win32Exception)
                {
                    continue;
                }

                string? executablePath;
                try
                {
                    executablePath = process.MainModule?.FileName;
                }
                catch (InvalidOperationException)
                {
                    if (string.Equals(processName, "larp", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }
                catch (Win32Exception)
                {
                    if (string.Equals(processName, "larp", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }
                catch (NotSupportedException)
                {
                    if (string.Equals(processName, "larp", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    continue;
                }

                var fullExecutablePath = Path.GetFullPath(executablePath);
                if (fullExecutablePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string? GetLatestBackupDirectory(string installationDirectory)
    {
        var backupRoot = Path.Combine(installationDirectory, BackupFolderName);
        if (!Directory.Exists(backupRoot))
        {
            return null;
        }

        if ((File.GetAttributes(backupRoot) & FileAttributes.ReparsePoint) != 0)
        {
            return null;
        }

        return Directory.EnumerateDirectories(backupRoot)
            .Select(TryReadBackup)
            .Where(backup => backup is not null)
            .OrderByDescending(backup => backup!.CreatedUtc)
            .Select(backup => backup!.Directory)
            .FirstOrDefault();
    }

    internal async Task InstallAsync(
        string installationDirectory,
        ReleaseAsset release,
        ReleaseAsset mfgRelease,
        IProgress<UpdaterProgress> progress,
        CancellationToken cancellationToken)
    {
        EnsureValidAndGameClosed(installationDirectory);

        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(), "LarpOptiScalerUpdater-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        var archivePath = Path.Combine(temporaryDirectory, release.AssetName);
        var mfgArchivePath = Path.Combine(temporaryDirectory, mfgRelease.AssetName);
        var extractedDirectory = Path.Combine(temporaryDirectory, "extracted");
        var mfgDirectory = Path.Combine(temporaryDirectory, "mfg");

        try
        {
            progress.Report(new UpdaterProgress("Downloading the official Nightly archive...", 0));
            var downloadProgress = new Progress<long>(received =>
            {
                var percentage = release.Size > 0
                    ? (int)Math.Clamp(received * 34d / release.Size, 0, 34)
                    : 0;
                progress.Report(new UpdaterProgress(
                    $"Downloading OptiScaler: {received / 1024d / 1024d:F1} MB", percentage));
            });
            await _releaseClient.DownloadAsync(
                release, archivePath, downloadProgress, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new UpdaterProgress("Downloading MFG Unlocker...", 35));
            var mfgDownloadProgress = new Progress<long>(received =>
            {
                var percentage = mfgRelease.Size > 0
                    ? 35 + (int)Math.Clamp(received * 30d / mfgRelease.Size, 0, 30)
                    : 35;
                progress.Report(new UpdaterProgress(
                    $"Downloading MFG Unlocker: {received / 1024d / 1024d:F1} MB", percentage));
            });
            await _releaseClient.DownloadAsync(
                mfgRelease, mfgArchivePath, mfgDownloadProgress, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new UpdaterProgress("Validating and extracting OptiScaler...", 66));
            await Task.Run(
                () => ArchiveExtractor.Extract(
                    archivePath,
                    extractedDirectory,
                    new Progress<double>(value =>
                        progress.Report(new UpdaterProgress(
                            "Extracting verified OptiScaler files...",
                            66 + (int)(value * 16))))),
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new UpdaterProgress("Validating MFG Unlocker archive...", 83));
            var extractedMfgPlugin = await Task.Run(
                () => MfgUnlockerExtractor.ExtractPlugin(mfgArchivePath, mfgDirectory),
                cancellationToken);
            progress.Report(new UpdaterProgress("Backing up and installing OptiScaler and MFG Unlocker...", 90));
            await Task.Run(() =>
            {
                EnsureValidAndGameClosed(installationDirectory);
                InstallFiles(
                    installationDirectory,
                    extractedDirectory,
                    extractedMfgPlugin,
                    warning => progress.Report(new UpdaterProgress(warning, 100)));
            }, cancellationToken);

            progress.Report(new UpdaterProgress(
                $"Installed OptiScaler {release.Version} and MFG Unlocker {mfgRelease.Version}.", 100));
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporaryDirectory))
                {
                    Directory.Delete(temporaryDirectory, true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                progress.Report(new UpdaterProgress(
                    $"Warning: temporary download files could not be removed from {temporaryDirectory}: {exception.Message}",
                    100));
            }
        }
    }

    internal async Task RestoreLatestBackupAsync(
        string installationDirectory,
        IProgress<UpdaterProgress> progress,
        CancellationToken cancellationToken)
    {
        EnsureValidAndGameClosed(installationDirectory);
        var backupDirectory = GetLatestBackupDirectory(installationDirectory);
        if (backupDirectory is null)
        {
            throw new InvalidOperationException("No valid OptiScaler backup was found.");
        }

        progress.Report(new UpdaterProgress("Restoring the latest OptiScaler backup...", 20));
        await Task.Run(() =>
        {
            EnsureValidAndGameClosed(installationDirectory);
            var rollback = CreateTemporarySnapshot(installationDirectory);
            try
            {
                RestoreSnapshot(installationDirectory, backupDirectory);
            }
            catch
            {
                RestoreSnapshot(installationDirectory, rollback);
                throw;
            }
            finally
            {
                DeleteDirectoryIfExists(rollback);
            }
        }, cancellationToken);

        progress.Report(new UpdaterProgress("Backup restored.", 100));
    }

    private static void InstallFiles(
        string installationDirectory,
        string extractedDirectory,
        string mfgPluginPath,
        Action<string> warning)
    {
        var workDirectory = Path.Combine(
            installationDirectory, ".OptiScalerUpdater-" + Guid.NewGuid().ToString("N"));
        var preparedDirectory = Path.Combine(workDirectory, "prepared");
        Directory.CreateDirectory(preparedDirectory);

        try
        {
            var configPath = Path.Combine(installationDirectory, "OptiScaler.ini");
            var configSource = File.Exists(configPath)
                ? File.ReadAllBytes(configPath)
                : File.ReadAllBytes(Path.Combine(extractedDirectory, "OptiScaler.ini"));
            File.WriteAllBytes(
                Path.Combine(preparedDirectory, "OptiScaler.ini"),
                IniConfiguration.ApplyRequiredSettings(configSource));

            var oldOptiDirectory = Path.Combine(installationDirectory, "OptiScaler");
            var preparedOptiDirectory = Path.Combine(preparedDirectory, "OptiScaler");
            if (Directory.Exists(oldOptiDirectory))
            {
                CopyDirectorySafely(oldOptiDirectory, preparedOptiDirectory);
            }
            else
            {
                Directory.CreateDirectory(preparedOptiDirectory);
            }

            var releaseOptiDirectory = Path.Combine(extractedDirectory, "OptiScaler");
            if (Directory.Exists(releaseOptiDirectory))
            {
                CopyDirectorySafely(releaseOptiDirectory, preparedOptiDirectory, overwrite: true);
            }

            var pluginDirectory = Path.Combine(preparedOptiDirectory, "plugins");
            Directory.CreateDirectory(pluginDirectory);
            File.Copy(
                mfgPluginPath,
                Path.Combine(pluginDirectory, "MFGUnlocker.asi"),
                overwrite: true);

            var backup = CreateBackup(installationDirectory);
            try
            {
                EnsureValidAndGameClosed(installationDirectory);
                ReplaceDirectory(
                    Path.Combine(preparedDirectory, "OptiScaler"),
                    oldOptiDirectory);
                ReplaceFile(
                    Path.Combine(extractedDirectory, "OptiScaler.dll"),
                    Path.Combine(installationDirectory, "dxgi.dll"));
                DeleteFileIfExists(Path.Combine(installationDirectory, "OptiScaler.dll"));
                ReplaceFile(
                    Path.Combine(preparedDirectory, "OptiScaler.ini"),
                    Path.Combine(installationDirectory, "OptiScaler.ini"));
            }
            catch
            {
                RestoreSnapshot(installationDirectory, backup);
                throw;
            }
        }
        finally
        {
            try
            {
                DeleteDirectoryIfExists(workDirectory);
            }
            catch (IOException exception)
            {
                warning($"Warning: temporary staging files could not be removed: {exception.Message}");
            }
            catch (UnauthorizedAccessException exception)
            {
                warning($"Warning: temporary staging files could not be removed: {exception.Message}");
            }
        }
    }

    private static string CreateBackup(string installationDirectory)
    {
        var backupRoot = Path.Combine(installationDirectory, BackupFolderName);
        if (Directory.Exists(backupRoot) || File.Exists(backupRoot))
        {
            RejectReparsePoint(backupRoot);
        }

        Directory.CreateDirectory(backupRoot);
        var backupDirectory = Path.Combine(
            backupRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                        Guid.NewGuid().ToString("N")[..8]);
        var snapshotDirectory = Path.Combine(backupDirectory, "snapshot");
        Directory.CreateDirectory(snapshotDirectory);

        var manifest = new BackupManifest
        {
            CreatedUtc = DateTime.UtcNow,
            Files = ManagedFiles.ToDictionary(
                relative => relative,
                relative => File.Exists(Path.Combine(installationDirectory, relative)),
                StringComparer.OrdinalIgnoreCase),
            OptiScalerDirectoryExists = Directory.Exists(
                Path.Combine(installationDirectory, "OptiScaler"))
        };

        try
        {
            foreach (var (relative, exists) in manifest.Files)
            {
                if (exists)
                {
                    CopyFileSafely(
                        Path.Combine(installationDirectory, relative),
                        Path.Combine(snapshotDirectory, relative));
                }
            }

            if (manifest.OptiScalerDirectoryExists)
            {
                CopyDirectorySafely(
                    Path.Combine(installationDirectory, "OptiScaler"),
                    Path.Combine(snapshotDirectory, "OptiScaler"));
            }

            File.WriteAllText(
                Path.Combine(backupDirectory, ManifestName),
                JsonSerializer.Serialize(manifest, JsonOptions));
            return backupDirectory;
        }
        catch
        {
            DeleteDirectoryIfExists(backupDirectory);
            throw;
        }
    }

    private static string CreateTemporarySnapshot(string installationDirectory)
    {
        var snapshotRoot = Path.Combine(
            Path.GetTempPath(), "LarpOptiScalerRestore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(snapshotRoot);
        var snapshotDirectory = Path.Combine(snapshotRoot, "snapshot");
        Directory.CreateDirectory(snapshotDirectory);
        var manifest = new BackupManifest
        {
            CreatedUtc = DateTime.UtcNow,
            Files = ManagedFiles.ToDictionary(
                relative => relative,
                relative => File.Exists(Path.Combine(installationDirectory, relative)),
                StringComparer.OrdinalIgnoreCase),
            OptiScalerDirectoryExists = Directory.Exists(
                Path.Combine(installationDirectory, "OptiScaler"))
        };

        try
        {
            foreach (var (relative, exists) in manifest.Files)
            {
                if (exists)
                {
                    CopyFileSafely(
                        Path.Combine(installationDirectory, relative),
                        Path.Combine(snapshotDirectory, relative));
                }
            }

            if (manifest.OptiScalerDirectoryExists)
            {
                CopyDirectorySafely(
                    Path.Combine(installationDirectory, "OptiScaler"),
                    Path.Combine(snapshotDirectory, "OptiScaler"));
            }

            File.WriteAllText(
                Path.Combine(snapshotRoot, ManifestName),
                JsonSerializer.Serialize(manifest, JsonOptions));
            return snapshotRoot;
        }
        catch
        {
            DeleteDirectoryIfExists(snapshotRoot);
            throw;
        }
    }

    private static void RestoreSnapshot(string installationDirectory, string backupDirectory)
    {
        var backup = TryReadBackup(backupDirectory)
            ?? throw new InvalidDataException("The selected backup is damaged or incomplete.");
        var snapshotDirectory = Path.Combine(backup.Directory, "snapshot");

        foreach (var relative in ManagedFiles)
        {
            DeleteFileIfExists(Path.Combine(installationDirectory, relative));
        }

        DeleteDirectoryIfExists(Path.Combine(installationDirectory, "OptiScaler"));

        foreach (var (relative, exists) in backup.Manifest.Files)
        {
            if (exists)
            {
                CopyFileSafely(
                    Path.Combine(snapshotDirectory, relative),
                    Path.Combine(installationDirectory, relative));
            }
        }

        if (backup.Manifest.OptiScalerDirectoryExists)
        {
            CopyDirectorySafely(
                Path.Combine(snapshotDirectory, "OptiScaler"),
                Path.Combine(installationDirectory, "OptiScaler"));
        }
    }

    private static BackupInfo? TryReadBackup(string directory)
    {
        try
        {
            RejectReparsePoint(directory);
            var manifestPath = Path.Combine(directory, ManifestName);
            if (!File.Exists(manifestPath))
            {
                return null;
            }

            RejectReparsePoint(manifestPath);
            var manifest = JsonSerializer.Deserialize<BackupManifest>(
                File.ReadAllText(manifestPath), JsonOptions);
            if (manifest is null ||
                manifest.Files is null ||
                manifest.CreatedUtc == default ||
                manifest.Files.Count != ManagedFiles.Length ||
                ManagedFiles.Any(relative => !manifest.Files.ContainsKey(relative)))
            {
                return null;
            }

            var snapshot = Path.Combine(directory, "snapshot");
            if (!Directory.Exists(snapshot))
            {
                return null;
            }

            ValidateTreeHasNoReparsePoints(snapshot);
            foreach (var (relative, exists) in manifest.Files)
            {
                if (exists && !File.Exists(Path.Combine(snapshot, relative)))
                {
                    return null;
                }
            }

            if (manifest.OptiScalerDirectoryExists &&
                !Directory.Exists(Path.Combine(snapshot, "OptiScaler")))
            {
                return null;
            }

            return new BackupInfo(directory, manifest.CreatedUtc, manifest);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ValidateTreeHasNoReparsePoints(string directory)
    {
        RejectReparsePoint(directory);
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            RejectReparsePoint(entry);
            if (Directory.Exists(entry))
            {
                ValidateTreeHasNoReparsePoints(entry);
            }
        }
    }

    private static void EnsureValidAndGameClosed(string installationDirectory)
    {
        var validationError = ValidateInstallationDirectory(installationDirectory);
        if (validationError is not null)
        {
            throw new InvalidOperationException(validationError);
        }

        foreach (var relative in ManagedFiles)
        {
            var path = Path.Combine(installationDirectory, relative);
            if (Directory.Exists(path))
            {
                throw new IOException($"A folder exists where the managed file '{relative}' should be.");
            }

            if (File.Exists(path))
            {
                RejectReparsePoint(path);
            }
        }

        var optiDirectory = Path.Combine(installationDirectory, "OptiScaler");
        if (File.Exists(optiDirectory))
        {
            throw new IOException("A file exists where the OptiScaler folder should be.");
        }

        if (Directory.Exists(optiDirectory))
        {
            RejectReparsePoint(optiDirectory);
        }

        var backupRoot = Path.Combine(installationDirectory, BackupFolderName);
        if (Directory.Exists(backupRoot) || File.Exists(backupRoot))
        {
            RejectReparsePoint(backupRoot);
            if (File.Exists(backupRoot))
            {
                throw new IOException("A file exists where the OptiScaler backup folder should be.");
            }
        }

        if (IsLarpRunning(installationDirectory))
        {
            throw new InvalidOperationException(
                "Close the LARP game before installing or restoring OptiScaler.");
        }
    }

    private static void ReplaceFile(string source, string destination)
    {
        var temporary = destination + ".updater-new";
        DeleteFileIfExists(temporary);
        try
        {
            File.Copy(source, temporary, true);
            File.Move(temporary, destination, true);
        }
        finally
        {
            DeleteFileIfExists(temporary);
        }
    }

    private static void ReplaceDirectory(string source, string destination)
    {
        var temporary = destination + ".updater-new";
        DeleteDirectoryIfExists(temporary);
        try
        {
            CopyDirectorySafely(source, temporary);
            DeleteDirectoryIfExists(destination);
            Directory.Move(temporary, destination);
        }
        finally
        {
            DeleteDirectoryIfExists(temporary);
        }
    }

    private static void CopyFileSafely(string source, string destination)
    {
        RejectReparsePoint(source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, true);
    }

    private static void CopyDirectorySafely(
        string source,
        string destination,
        bool overwrite = false)
    {
        RejectReparsePoint(source);
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            RejectReparsePoint(entry);
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if (Directory.Exists(entry))
            {
                CopyDirectorySafely(entry, target, overwrite);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(entry, target, overwrite);
            }
        }
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(
                $"Refusing to modify a symbolic link or junction: {path}");
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            RejectReparsePoint(path);
            File.Delete(path);
        }
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            RejectReparsePoint(path);
            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                if (Directory.Exists(entry))
                {
                    DeleteDirectoryIfExists(entry);
                }
                else
                {
                    DeleteFileIfExists(entry);
                }
            }

            Directory.Delete(path);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class BackupManifest
    {
        public DateTime CreatedUtc { get; set; }
        public Dictionary<string, bool> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public bool OptiScalerDirectoryExists { get; set; }
    }

    private sealed record BackupInfo(string Directory, DateTime CreatedUtc, BackupManifest Manifest);
}
