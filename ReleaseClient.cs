using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace OptiScalerUpdater;

internal sealed record ReleaseAsset(
    string Version,
    string AssetName,
    Uri DownloadUri,
    long Size,
    string? Sha256,
    string Repository);

internal sealed class ReleaseClient : IDisposable
{
    private const string OptiScalerRepository = "optiscaler/OptiScaler-nightly";
    private const string Bundle = "ShyVortex/dlss-unlocked";
    private static bool IsBundle(string name) =>
        name.StartsWith("dlss-unlocked-standalone-", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    internal Task<ReleaseAsset> GetUnlockedAsync(CancellationToken token) =>
        GetLatestAssetAsync(Bundle, IsBundle, token);
    private const string MfgUnlockerRepository = "dashdogy/MFG-Unlocker";
    private static readonly HashSet<string> OfficialRepositories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            OptiScalerRepository, Bundle,
            MfgUnlockerRepository
        };
    private static readonly HashSet<string> DownloadHosts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "release-assets.githubusercontent.com",
            "objects.githubusercontent.com"
        };

    private readonly HttpClient _httpClient;

    internal ReleaseClient(HttpMessageHandler? handler = null)
    {
        _httpClient = new HttpClient(
            handler ?? new HttpClientHandler { AllowAutoRedirect = false },
            disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("OptiScaler-Updater/1.0");
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    internal async Task<ReleaseAsset> GetLatestAsync(CancellationToken cancellationToken)
    {
        return await GetLatestAssetAsync(
            OptiScalerRepository,
            name => name.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase),
            cancellationToken);
    }

    internal async Task<ReleaseAsset> GetLatestMfgUnlockerAsync(
        CancellationToken cancellationToken)
    {
        return await GetLatestAssetAsync(
            MfgUnlockerRepository,
            name => name.StartsWith("MFGUnlocker", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
            cancellationToken);
    }

    private async Task<ReleaseAsset> GetLatestAssetAsync(
        string repository,
        Func<string, bool> isExpectedAsset,
        CancellationToken cancellationToken)
    {
        var releasesApi = $"https://api.github.com/repos/{repository}/releases?per_page=20";
        using var response = await _httpClient.GetAsync(
            releasesApi, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("GitHub returned an unexpected releases response.");
        }

        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean())
            {
                continue;
            }

            var assets = release.GetProperty("assets");
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                var downloadUrl = asset.GetProperty("browser_download_url").GetString();
                var size = asset.GetProperty("size").GetInt64();
                if (!string.IsNullOrWhiteSpace(name) &&
                    isExpectedAsset(name) &&
                    !IsSafeAssetName(name))
                {
                    throw new InvalidDataException("The release contains an unsafe asset name.");
                }

                if (string.IsNullOrWhiteSpace(name) ||
                    !isExpectedAsset(name) ||
                    string.IsNullOrWhiteSpace(downloadUrl) ||
                    size <= 0 ||
                    size > 2L * 1024 * 1024 * 1024)
                {
                    continue;
                }

                if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
                    !IsOfficialAssetUri(uri, repository, name))
                {
                    throw new InvalidDataException(
                        "The release contains an unexpected download URL.");
                }

                var tag = release.GetProperty("tag_name").GetString();
                if (string.IsNullOrWhiteSpace(tag))
                {
                    throw new InvalidDataException("The release is missing its version tag.");
                }

                var digest = asset.TryGetProperty("digest", out var digestElement)
                    ? digestElement.GetString()
                    : null;
                var sha256 = ParseSha256(digest);
                return new ReleaseAsset(tag, name, uri, size, sha256, repository);
            }
        }

        throw new InvalidDataException($"No expected downloadable asset was found in {repository} releases.");
    }

    internal async Task DownloadAsync(
        ReleaseAsset release,
        string destination,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        if (!OfficialRepositories.Contains(release.Repository) ||
            !IsSafeAssetName(release.AssetName) ||
            !IsExpectedAssetName(release.Repository, release.AssetName) ||
            !IsOfficialAssetUri(release.DownloadUri, release.Repository, release.AssetName))
        {
            throw new InvalidDataException("The download URL is not an approved official release asset.");
        }

        using var response = await SendOfficialAssetRequestAsync(
            release.DownloadUri, release.Repository, release.AssetName, cancellationToken);

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(
            destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > release.Size || total > 2L * 1024 * 1024 * 1024)
            {
                throw new InvalidDataException("The downloaded archive is larger than expected.");
            }

            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            progress?.Report(total);
        }

        await output.FlushAsync(cancellationToken);
        if (total != release.Size)
        {
            throw new InvalidDataException(
                $"The download was incomplete ({total:N0} of {release.Size:N0} bytes).");
        }

        if (release.Sha256 is not null)
        {
            var actual = Convert.ToHexString(hash.GetHashAndReset());
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actual),
                    Convert.FromHexString(release.Sha256)))
            {
                throw new InvalidDataException("The downloaded archive failed its SHA-256 check.");
            }
        }
    }

    private async Task<HttpResponseMessage> SendOfficialAssetRequestAsync(
        Uri initialUri,
        string repository,
        string assetName,
        CancellationToken cancellationToken)
    {
        var currentUri = initialUri;
        for (var redirectCount = 0; redirectCount <= 5; redirectCount++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode is HttpStatusCode.MovedPermanently or
                HttpStatusCode.Redirect or
                HttpStatusCode.SeeOther or
                HttpStatusCode.TemporaryRedirect or
                HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null)
                {
                    throw new InvalidDataException("The official asset returned a redirect without a location.");
                }

                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!IsTrustedRedirectUri(nextUri, repository, assetName))
                {
                    throw new InvalidDataException("The asset redirected to an untrusted download host.");
                }

                currentUri = nextUri;
                continue;
            }

            if (!IsTrustedRedirectUri(currentUri, repository, assetName))
            {
                response.Dispose();
                throw new InvalidDataException("The asset response came from an untrusted download host.");
            }

            response.EnsureSuccessStatusCode();
            return response;
        }

        throw new InvalidDataException("The official asset redirected too many times.");
    }

    private static bool IsTrustedRedirectUri(Uri uri, string repository, string assetName) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort &&
        DownloadHosts.Contains(uri.Host) &&
        (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
         IsOfficialAssetUri(uri, repository, assetName));

    private static bool IsOfficialAssetUri(Uri uri, string repository, string assetName)
    {
        var officialAssetPath = $"/{repository}/releases/download/";
        var expectedFileName = "/" + Uri.EscapeDataString(assetName);
        return uri.Scheme == Uri.UriSchemeHttps &&
               string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.IsDefaultPort &&
               uri.AbsolutePath.StartsWith(officialAssetPath, StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.EndsWith(expectedFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExpectedAssetName(string repository, string name) => repository == Bundle ? IsBundle(name) :
        string.Equals(repository, OptiScalerRepository, StringComparison.OrdinalIgnoreCase)
            ? name.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase) &&
              name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
            : string.Equals(repository, MfgUnlockerRepository, StringComparison.OrdinalIgnoreCase) &&
              name.StartsWith("MFGUnlocker", StringComparison.OrdinalIgnoreCase) &&
              name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsSafeAssetName(string name) =>
        string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal) &&
        !name.Contains('/') &&
        !name.Contains('\\') &&
        !name.Any(character =>
            char.IsControl(character) || Path.GetInvalidFileNameChars().Contains(character));

    private static string? ParseSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return null;
        }

        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The release asset has an unsupported checksum format.");
        }

        var value = digest[prefix.Length..];
        if (value.Length != 64 || !value.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("The release asset has an invalid SHA-256 checksum.");
        }

        return value;
    }

    public void Dispose() => _httpClient.Dispose();
}
