using System.Diagnostics;
using System.ComponentModel;
using System.Text.Json;

namespace OptiScalerUpdater;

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
        "OptiScaler.ini", "nvngx.dll_dlssnr.dll", "nvngx_dlssnr.dll"
    ];
    internal static bool IsUnlocked(string dir) =>
        File.Exists(Path.Combine(dir, "OptiScaler", "dlssg_sm86", "dlssg_sm86.dll"));

    internal static void ExtractBundle(string archive, string target)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(archive);
        var proxy = zip.Entries.Single(e => e.Name.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase));
        var prefix = proxy.FullName[..^proxy.Name.Length];
        Directory.CreateDirectory(target);
        long remaining = 3L << 30;
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith(prefix) || entry.Name.Length == 0) continue;
            var name = entry.FullName[prefix.Length..].Replace('\\','/');
            if (!ManagedFiles.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                !name.StartsWith("OptiScaler/", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Licenses/", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith("OptiScaler/dlssg_sm86/dlssg_sm86/sr/", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("OptiScaler/dlssg_sm86/dlssg_sm86/rr/", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Split('/').Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || (remaining -= entry.Length) < 0)
                throw new InvalidDataException("Invalid standalone archive.");
            if (name.StartsWith("Licenses/", StringComparison.OrdinalIgnoreCase)) name = "OptiScaler/" + name;
            var file = Path.Combine(target, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var input = entry.Open();
            using var output = File.Open(file, FileMode.CreateNew);
            input.CopyTo(output);
        }
        if (!IsUnlocked(target) || ManagedFiles.Where(n => n != "OptiScaler.dll")
            .Any(n => !File.Exists(Path.Combine(target,n)) || new FileInfo(Path.Combine(target,n)).Length == 0))
            throw new InvalidDataException("Incomplete DLSS Unlocked standalone package.");
        File.Move(Path.Combine(target,"dxgi.dll"), Path.Combine(target,"OptiScaler.dll"));
    }
    private readonly ReleaseClient _releaseClient;

    internal InstallationManager(ReleaseClient releaseClient)
    {
        _releaseClient = releaseClient;
    }

    internal static string? ValidateInstallationDirectory(string directory)
    {
        return RunnerDirectoryValidator.IsValidBinDirectory(directory)
            ? null
            : RunnerDirectoryValidator.GetValidationError(directory);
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
            ? (IsUnlocked(directory) ? $"DLSS Unlocked (OptiScaler {versionText})" : $"OptiScaler {versionText}")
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

    internal static bool IsRunnerRunning(string installationDirectory)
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
                    if (File.Exists(Path.Combine(root, processName + ".exe")))
                    {
                        return true;
                    }

                    continue;
                }
                catch (Win32Exception)
                {
                    if (File.Exists(Path.Combine(root, processName + ".exe")))
                    {
                        return true;
                    }

                    continue;
                }
                catch (NotSupportedException)
                {
                    if (File.Exists(Path.Combine(root, processName + ".exe")))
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

    internal static string? GetLatestBackupDirectory(string installationDirectory, bool uninstall = false)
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
            .Where(b => !uninstall || (!b!.Manifest.Files["dxgi.dll"] && !b.Manifest.Files["OptiScaler.dll"] && !b.Manifest.OptiScalerDirectoryExists && b.Manifest.Files.Count == ManagedFiles.Length))
            .OrderByDescending(backup => backup!.CreatedUtc)
            .Select(backup => backup!.Directory)
            .FirstOrDefault();
    }

    internal async Task InstallAsync(
        string installationDirectory,
        ReleaseAsset release,
        ReleaseAsset? mfgRelease,
        IProgress<UpdaterProgress> progress,
        CancellationToken cancellationToken)
    {
        EnsureValidAndGameClosed(installationDirectory);

        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(), "OptiScalerUpdater-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        var archivePath = Path.Combine(temporaryDirectory, release.AssetName);
        var mfgArchivePath = Path.Combine(temporaryDirectory, mfgRelease?.AssetName ?? "unused");
        var extractedDirectory = Path.Combine(temporaryDirectory, "extracted");
        var mfgDirectory = Path.Combine(temporaryDirectory, "mfg");

        try
        {
            var packageName = mfgRelease is null ? "DLSS Unlocked" : "OptiScaler";
            progress.Report(new UpdaterProgress($"Downloading {packageName}...", 0));
            var downloadProgress = new Progress<long>(received =>

            {
                var percentage = release.Size > 0
                    ? (int)Math.Clamp(received * 34d / release.Size, 0, 34)
                    : 0;
                progress.Report(new UpdaterProgress(
                    $"Downloading {packageName}: {received / 1024d / 1024d:F1} MB", percentage));
            });
            await _releaseClient.DownloadAsync(
                release, archivePath, downloadProgress, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (mfgRelease is null)
            {
                progress.Report(new UpdaterProgress("Extracting DLSS Unlocked...", 55));
                await Task.Run(() => ExtractBundle(archivePath, extractedDirectory), cancellationToken);
                File.Delete(archivePath);
                progress.Report(new UpdaterProgress("Installing DLSS Unlocked...", 90));
                await Task.Run(() => InstallFiles(installationDirectory, extractedDirectory, null,
                    warning => progress.Report(new UpdaterProgress(warning, 100))), cancellationToken);
                progress.Report(new UpdaterProgress($"Installed DLSS Unlocked {release.Version}", 100));
                return;
            }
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
            progress.Report(new UpdaterProgress("Installing OptiScaler and MFG Unlocker...", 90));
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
        CancellationToken cancellationToken, bool uninstall = false)
    {
        EnsureValidAndGameClosed(installationDirectory);
        var backupDirectory = GetLatestBackupDirectory(installationDirectory, uninstall);
        if (backupDirectory is null)
        {
            throw new InvalidOperationException("No valid OptiScaler backup was found.");
        }

        progress.Report(new UpdaterProgress("Restoring the latest OptiScaler backup...", 20));
        await Task.Run(() =>
        {
            EnsureValidAndGameClosed(installationDirectory);
            if (IsUnlocked(installationDirectory))
            {
                ReplaceUnlocked(installationDirectory, () => RestoreSnapshot(installationDirectory, backupDirectory),
                    message => progress.Report(new UpdaterProgress(message, 100)));
                return;
            }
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
        string? mfgPluginPath,
        Action<string> warning)
    {
        var workDirectory = Path.Combine(
            installationDirectory, ".OptiScalerUpdater-" + Guid.NewGuid().ToString("N"));
        var preparedDirectory = Path.Combine(workDirectory, "prepared");
        Directory.CreateDirectory(preparedDirectory);

        try
        {
            var configPath = Path.Combine(installationDirectory, "OptiScaler.ini");
            var bundled = mfgPluginPath is null;
            var previousBundle = IsUnlocked(installationDirectory);
            var configSource = bundled == previousBundle && File.Exists(configPath)
                ? File.ReadAllBytes(configPath)
                : File.ReadAllBytes(Path.Combine(extractedDirectory, "OptiScaler.ini"));
            File.WriteAllBytes(
                Path.Combine(preparedDirectory, "OptiScaler.ini"),
                IniConfiguration.ApplyRequiredSettings(configSource, bundled));

            var oldOptiDirectory = Path.Combine(installationDirectory, "OptiScaler");
            var preparedOptiDirectory = Path.Combine(preparedDirectory, "OptiScaler");
            if (!bundled && !previousBundle && Directory.Exists(oldOptiDirectory))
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

            if (mfgPluginPath != null)
            {
                var plugins = Directory.CreateDirectory(Path.Combine(preparedOptiDirectory, "plugins"));
                File.Copy(mfgPluginPath, Path.Combine(plugins.FullName, "MFGUnlocker.asi"), true);
            }
            EnsureValidAndGameClosed(installationDirectory);
            void ApplyPackage()
            {
                foreach (var file in ManagedFiles.Skip(3))
                {
                    var destination = Path.Combine(installationDirectory, file);
                    if (bundled) ReplaceFile(Path.Combine(extractedDirectory, file), destination);
                    else if (previousBundle) DeleteFileIfExists(destination);
                }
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
            if (previousBundle)
            {
                ReplaceUnlocked(installationDirectory, ApplyPackage, warning);
                return;
            }

            var backup = CreateBackup(installationDirectory);
            try
            {
                ApplyPackage();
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
            Path.GetTempPath(), "OptiScalerRestore-" + Guid.NewGuid().ToString("N"));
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

        foreach (var relative in backup.Manifest.Files.Keys)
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
                manifest.Files.Count is not (3 or 5) ||
                ManagedFiles.Take(manifest.Files.Count).Any(relative => !manifest.Files.ContainsKey(relative)))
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

        if (IsRunnerRunning(installationDirectory))
        {
            throw new InvalidOperationException(
                "Close the game and runner before installing or restoring OptiScaler.");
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
        // Both paths are in the runner folder. Commit the staged tree without copying it again.
        DeleteDirectoryIfExists(destination);
        Directory.Move(source, destination);
    }

    private static void ReplaceUnlocked(string directory, Action apply, Action<string> warn)
    {
        // Rename in place so a failed update can be reversed without duplicating the bundle.
        var holding = Path.Combine(directory, ".OptiScalerRollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(holding);
        var applying = false;
        try
        {
            foreach (var file in ManagedFiles)
            {
                var path = Path.Combine(directory, file);
                if (File.Exists(path)) File.Move(path, Path.Combine(holding, file));
            }
            Directory.Move(Path.Combine(directory, "OptiScaler"), Path.Combine(holding, "OptiScaler"));
            applying = true;
            apply();
        }
        catch (Exception failure)
        {
            try
            {
                if (applying)
                {
                    DeleteDirectoryIfExists(Path.Combine(directory, "OptiScaler"));
                    foreach (var file in ManagedFiles) DeleteFileIfExists(Path.Combine(directory, file));
                }
                foreach (var file in ManagedFiles)
                {
                    var saved = Path.Combine(holding, file);
                    if (File.Exists(saved)) File.Move(saved, Path.Combine(directory, file));
                }
                var modules = Path.Combine(holding, "OptiScaler");
                if (Directory.Exists(modules)) Directory.Move(modules, Path.Combine(directory, "OptiScaler"));
                Directory.Delete(holding);
            }
            catch (Exception rollback)
            {
                throw new IOException($"Recovery incomplete. Remaining original files are in {holding}.",
                    new AggregateException(failure, rollback));
            }
            throw;
        }

        try { DeleteDirectoryIfExists(holding); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"Could not remove previous DLSS Unlocked files in {holding}: {ex.Message}");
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
