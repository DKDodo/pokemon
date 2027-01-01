using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SahaRehberi;

internal sealed record AppRelease(string Tag, Version Version, Uri Download, long Size, string Sha256)
{
    public bool IsNewer => Version > AppUpdates.Current;
}

internal static partial class AppUpdates
{
    public const string ReleasesPage = "https://github.com/DKDodo/pokemon/releases";
    private const string AssetName = "PokemonMMO-Saha-Rehberi.exe";
    private const string Feed = "https://api.github.com/repos/DKDodo/pokemon/releases/latest";
    private const int MaxFeedBytes = 262144;
    private const long MaxExeBytes = 256 * 1024 * 1024;
    private static readonly HttpClient Client = CreateClient();
    private static readonly HttpClient Downloads = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = Timeout.InfiniteTimeSpan };

    public static Version Current { get; } = CurrentVersion();

    private sealed record ReleaseDocument(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("assets")] Asset[] Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string DownloadUrl,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);

    [GeneratedRegex(@"^v\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex StableTag();

    [GeneratedRegex(@"^sha256:([a-fA-F0-9]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex AssetDigest();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = MaxFeedBytes
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PokemonMMO-Saha-Rehberi");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    private static Version CurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? new Version(0, 0, 0) : new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    public static async Task<AppRelease> GetLatest(CancellationToken token)
    {
        using var response = await Client.GetAsync(Feed, HttpCompletionOption.ResponseContentRead, token);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        return Read(bytes);
    }

    internal static AppRelease Read(byte[] bytes)
    {
        var release = JsonSerializer.Deserialize<ReleaseDocument>(bytes, Codec.Json);
        if (release?.Tag is null || !StableTag().IsMatch(release.Tag)
            || !Version.TryParse(release.Tag[1..], out var version))
            throw new InvalidDataException("GitHub sürüm etiketi geçersiz.");

        var expected = ReleasesPage + "/download/" + release.Tag + "/" + AssetName;
        var asset = release.Assets?.FirstOrDefault(asset => asset.Name == AssetName
            && string.Equals(asset.DownloadUrl, expected, StringComparison.Ordinal));
        if (asset is null) throw new InvalidDataException("Sürümün Windows EXE bağlantısı bulunamadı.");
        var digest = AssetDigest().Match(asset.Digest ?? "");
        if (asset.Size <= 0 || asset.Size > MaxExeBytes || !digest.Success)
            throw new InvalidDataException("GitHub, EXE için geçerli boyut ve SHA-256 bilgisi sunmadı.");
        return new AppRelease(release.Tag, version, new Uri(expected), asset.Size, digest.Groups[1].Value);
    }

    public static async Task Download(AppRelease release, string destination, IProgress<int>? progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await OpenDownload(release.Download, timeout.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long size && size != release.Size)
            throw new InvalidDataException("İndirme boyutu GitHub yayın bilgisiyle eşleşmiyor.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var incoming = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        long received = 0;
        await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
        {
            var buffer = new byte[128 * 1024];
            int previousPercent = -1;
            int count;
            while ((count = await incoming.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
            {
                received += count;
                if (received > release.Size) throw new InvalidDataException("İndirme beklenenden büyük.");
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                int percent = (int)(received * 100 / release.Size);
                if (percent != previousPercent) progress?.Report(percent);
                previousPercent = percent;
            }
            await output.FlushAsync(timeout.Token).ConfigureAwait(false);
        }

        if (received != release.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("İndirilen EXE eksik veya SHA-256 değeri eşleşmiyor.");
        if (ExecutableVersion(destination) != release.Version)
            throw new InvalidDataException("İndirilen EXE’nin sürümü GitHub etiketiyle eşleşmiyor.");
    }

    internal static Version ExecutableVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        if (!string.Equals(info.OriginalFilename, "SahaRehberi.dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Dosya, Saha Rehberi’nin Windows EXE’si olarak tanınmadı.");
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    private static async Task<HttpResponseMessage> OpenDownload(Uri address, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 4; redirects++)
        {
            if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length != 0
                || address.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("EXE indirmesi beklenmeyen bir adrese yönlendirildi.");

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("PokemonMMO-Saha-Rehberi");
            var response = await Downloads.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;

            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not Uri location)
                    response.EnsureSuccessStatusCode();
                else
                    address = new Uri(address, location);
            }
        }
        throw new InvalidDataException("EXE indirmesindeki yönlendirmeler tamamlanamadı.");
    }
}
