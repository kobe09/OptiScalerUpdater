using System.Text.RegularExpressions;
using SharpCompress.Archives;

namespace LarpOptiScalerUpdater;

internal static class ArchiveExtractor
{
    private const long MaximumExpandedBytes = 2L * 1024 * 1024 * 1024;
    private const int MaximumEntries = 50_000;

    internal static void Extract(string archivePath, string destination, IProgress<double>? progress)
    {
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var entries = archive.Entries.ToArray();
        if (entries.Length > MaximumEntries)
        {
            throw new InvalidDataException("The release archive contains too many entries.");
        }

        long expandedBytes = 0;
        var safeEntries = new List<(SharpCompress.Archives.IArchiveEntry Entry, string Key)>(entries.Length);
        foreach (var entry in entries)
        {
            var key = ValidateEntryPath(
                entry.Key ?? throw new InvalidDataException("The archive contains an unnamed entry."));
            if (!entry.IsDirectory)
            {
                if (entry.Size < 0)
                {
                    throw new InvalidDataException("The archive contains an entry with an invalid size.");
                }

                expandedBytes = checked(expandedBytes + entry.Size);
                if (expandedBytes > MaximumExpandedBytes)
                {
                    throw new InvalidDataException("The release archive expands beyond the safety limit.");
                }
            }

            safeEntries.Add((entry, key));
        }

        var dllEntries = safeEntries
            .Where(item => !item.Entry.IsDirectory &&
                           string.Equals(
                               item.Key.Split('/').Last(),
                               "OptiScaler.dll",
                               StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (dllEntries.Length != 1)
        {
            throw new InvalidDataException(
                "The archive does not contain exactly one OptiScaler.dll.");
        }

        var dllKey = dllEntries[0].Key;
        var prefix = dllKey[..(dllKey.LastIndexOf('/') + 1)];
        var selected = new Dictionary<string, SharpCompress.Archives.IArchiveEntry>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var (entry, key) in safeEntries)
        {
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = key[prefix.Length..];
            if (relative.Length == 0)
            {
                continue;
            }

            var isRequiredFile = string.Equals(relative, "OptiScaler.dll", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(relative, "OptiScaler.ini", StringComparison.OrdinalIgnoreCase);
            var isOptiScalerFile = relative.StartsWith("OptiScaler/", StringComparison.OrdinalIgnoreCase);
            if (!isRequiredFile && !isOptiScalerFile)
            {
                continue;
            }

            if (entry.IsDirectory)
            {
                continue;
            }

            if (!selected.TryAdd(relative, entry))
            {
                throw new InvalidDataException("The archive contains duplicate OptiScaler file paths.");
            }
        }

        if (!selected.ContainsKey("OptiScaler.dll") || !selected.ContainsKey("OptiScaler.ini"))
        {
            throw new InvalidDataException(
                "The archive is missing OptiScaler.dll or its default OptiScaler.ini.");
        }

        Directory.CreateDirectory(destination);
        var extracted = 0;
        long bytesWritten = 0;
        foreach (var (relative, entry) in selected)
        {
            var target = Path.GetFullPath(Path.Combine(
                destination, relative.Replace('/', Path.DirectorySeparatorChar)));
            var destinationPrefix = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
            if (!target.StartsWith(destinationPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("An archive entry escapes the extraction directory.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.OpenEntryStream();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[128 * 1024];
            long entryBytesWritten = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                entryBytesWritten += read;
                bytesWritten += read;
                if (entryBytesWritten > entry.Size || bytesWritten > MaximumExpandedBytes)
                {
                    throw new InvalidDataException("The archive expanded beyond its declared safety limits.");
                }

                output.Write(buffer, 0, read);
            }

            if (entryBytesWritten != entry.Size)
            {
                throw new InvalidDataException("An archive entry did not match its declared size.");
            }

            extracted++;
            progress?.Report((double)extracted / selected.Count);
        }
    }

    private static string ValidateEntryPath(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidDataException("The archive contains an empty entry path.");
        }

        var normalized = key.Replace('\\', '/');
        if (normalized.StartsWith("/", StringComparison.Ordinal) ||
            Regex.IsMatch(normalized, @"^[A-Za-z]:") ||
            normalized.Contains('\0'))
        {
            throw new InvalidDataException("The archive contains a rooted entry path.");
        }

        var segments = normalized.Split('/');
        if (segments.Any(segment =>
                segment is "." or ".." ||
                segment.Contains(':') ||
                segment.Contains('\0')))
        {
            throw new InvalidDataException("The archive contains an unsafe entry path.");
        }

        return normalized.TrimEnd('/');
    }
}
