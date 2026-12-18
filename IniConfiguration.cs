using System.Text;
using System.Text.RegularExpressions;

namespace OptiScalerUpdater;

internal static class IniConfiguration
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> StandardSettings =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Plugins"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["LoadAsiPlugins"] = "true"
            },
            ["FSR"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Fsr4Preset"] = "0"
            },
            ["FrameGen"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FGInput"] = "upscaler",
                ["FGOutput"] = "xefg"
            },
            ["XeFG"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["InterpolationCount"] = "2"
            }
        };

    // The standalone bundle manages its own plugins and interpolation count.
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> BundleSettings =
        StandardSettings.Where(pair => pair.Key is "FrameGen" or "FSR")
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

    internal static string ApplyRequiredSettings(string content, bool bundled = false)
    {
        ArgumentNullException.ThrowIfNull(content);

        var required = bundled ? BundleSettings : StandardSettings;
        var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" :
            content.Contains('\n') ? "\n" : "\r";
        var lines = Regex.Split(content, "\r\n|\n|\r").ToList();
        var seenSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<string>(lines.Count + 8);
        string? activeSection = null;
        var pendingSettings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            var sectionMatch = Regex.Match(line, @"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$");
            if (sectionMatch.Success)
            {
                AppendMissingSettings(output, activeSection, pendingSettings, required);
                activeSection = sectionMatch.Groups[1].Value.Trim();
                if (required.TryGetValue(activeSection, out var settings))
                {
                    seenSections.Add(activeSection);
                    pendingSettings = new HashSet<string>(settings.Keys, StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    pendingSettings.Clear();
                }

                output.Add(line);
                continue;
            }

            if (activeSection is not null &&
                required.TryGetValue(activeSection, out var activeSettings))
            {
                var matchingSetting = activeSettings.Keys.FirstOrDefault(key =>
                    Regex.IsMatch(line, @"^\s*" + Regex.Escape(key) + @"\s*=", RegexOptions.IgnoreCase));
                if (matchingSetting is not null)
                {
                    output.Add(ReplaceValue(line, matchingSetting, activeSettings[matchingSetting]));
                    pendingSettings.Remove(matchingSetting);
                    continue;
                }
            }

            output.Add(line);
        }

        AppendMissingSettings(output, activeSection, pendingSettings, required);

        foreach (var (section, settings) in required)
        {
            if (seenSections.Contains(section))
            {
                continue;
            }

            if (output.Count > 0 && output[^1].Length > 0)
            {
                output.Add(string.Empty);
            }

            output.Add($"[{section}]");
            output.AddRange(settings.Select(setting => $"{setting.Key}={setting.Value}"));
        }

        return string.Join(newline, output);
    }

    internal static byte[] ApplyRequiredSettings(byte[] content, bool bundled = false)
    {
        ArgumentNullException.ThrowIfNull(content);

        Encoding encoding;
        var offset = 0;
        if (content.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()))
        {
            encoding = new UTF8Encoding(true, true);
            offset = Encoding.UTF8.GetPreamble().Length;
        }
        else if (content.AsSpan().StartsWith(Encoding.Unicode.GetPreamble()))
        {
            encoding = new UnicodeEncoding(false, true, true);
            offset = Encoding.Unicode.GetPreamble().Length;
        }
        else if (content.AsSpan().StartsWith(Encoding.BigEndianUnicode.GetPreamble()))
        {
            encoding = new UnicodeEncoding(true, true, true);
            offset = Encoding.BigEndianUnicode.GetPreamble().Length;
        }
        else
        {
            try
            {
                encoding = new UTF8Encoding(false, true);
                _ = encoding.GetString(content);
            }
            catch (DecoderFallbackException)
            {
                encoding = Encoding.Latin1;
            }
        }

        var preamble = offset > 0 ? encoding.GetPreamble() : Array.Empty<byte>();
        var text = encoding.GetString(content, offset, content.Length - offset);
        return preamble.Concat(encoding.GetBytes(ApplyRequiredSettings(text, bundled))).ToArray();
    }

    private static string ReplaceValue(string line, string key, string value)
    {
        var expression = new Regex(
            @"^(?<prefix>\s*" + Regex.Escape(key) +
            @"\s*=\s*)(?<value>[^;#]*?)(?<spacing>\s*)(?<comment>[;#].*)?$",
            RegexOptions.IgnoreCase);
        var match = expression.Match(line);
        if (!match.Success)
        {
            return $"{key}={value}";
        }

        return match.Groups["prefix"].Value + value +
               match.Groups["spacing"].Value + match.Groups["comment"].Value;
    }

    private static void AppendMissingSettings(
        ICollection<string> output,
        string? section,
        ISet<string> pendingSettings,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> required)
    {
        if (section is null || !required.TryGetValue(section, out var settings))
        {
            return;
        }

        foreach (var key in pendingSettings)
        {
            output.Add($"{key}={settings[key]}");
        }

        pendingSettings.Clear();
    }
}
