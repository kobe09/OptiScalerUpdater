using System.IO.Compression;

namespace LarpOptiScalerUpdater;

internal static class MfgUnlockerExtractor
{
    private const long MaximumExpandedBytes = 128L * 1024 * 1024;
    private const int MaximumEntries = 1_000;

    internal static string ExtractPlugin(string archivePath, string destinationDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > MaximumEntries)
        {
            throw new InvalidDataException("The MFG Unlocker archive contains too many entries.");
        }

        ZipArchiveEntry? pluginEntry = null;
        long expandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var normalized = ValidateEntryPath(entry.FullName);
            var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixFileType == 0xA000)
            {
                throw new InvalidDataException("The MFG Unlocker archive contains a symbolic link.");
            }

            if (!normalized.EndsWith("/", StringComparison.Ordinal))
            {
                if (entry.Length < 0)
                {
                    throw new InvalidDataException("The MFG Unlocker archive contains an invalid entry size.");
                }

                expandedBytes = checked(expandedBytes + entry.Length);
                if (expandedBytes > MaximumExpandedBytes)
                {
                    throw new InvalidDataException("The MFG Unlocker archive expands beyond the safety limit.");
                }
            }

            if (string.Equals(
                    normalized.TrimEnd('/'),
                    "MFGUnlocker.dll",
                    StringComparison.OrdinalIgnoreCase))
            {
                if (pluginEntry is not null)
                {
                    throw new InvalidDataException("The MFG Unlocker archive contains duplicate plugin files.");
                }

                pluginEntry = entry;
            }
        }

        if (pluginEntry is null || pluginEntry.Length == 0)
        {
            throw new InvalidDataException("The release ZIP is missing MFGUnlocker.dll.");
        }

        Directory.CreateDirectory(destinationDirectory);
        var pluginPath = Path.Combine(destinationDirectory, "MFGUnlocker.dll");
        using var input = pluginEntry.Open();
        using var output = new FileStream(
            pluginPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[64 * 1024];
        long written = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            written += read;
            if (written > pluginEntry.Length || written > MaximumExpandedBytes)
            {
                throw new InvalidDataException("MFGUnlocker.dll expanded beyond its declared safety limit.");
            }

            output.Write(buffer, 0, read);
        }

        if (written != pluginEntry.Length)
        {
            throw new InvalidDataException("MFGUnlocker.dll did not match its declared archive size.");
        }

        return pluginPath;
    }

    private static string ValidateEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath) || entryPath.Contains('\0'))
        {
            throw new InvalidDataException("The MFG Unlocker archive contains an invalid entry path.");
        }

        var normalized = entryPath.Replace('\\', '/');
        if (normalized.StartsWith("/", StringComparison.Ordinal) ||
            (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':'))
        {
            throw new InvalidDataException("The MFG Unlocker archive contains a rooted entry path.");
        }

        if (normalized.Split('/').Any(segment =>
                segment is "." or ".." || segment.Contains(':') || segment.Contains('\0')))
        {
            throw new InvalidDataException("The MFG Unlocker archive contains an unsafe entry path.");
        }

        return normalized;
    }
}
