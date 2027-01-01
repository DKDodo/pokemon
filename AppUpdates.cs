using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SahaRehberi;

internal sealed record AppRelease(string Tag, Version Version, Uri Download)
{
    public bool IsNewer => Version > AppUpdates.Current;
}

internal static partial class AppUpdates
{
    public const string ReleasesPage = "https://github.com/DKDodo/pokemon/releases";
    private const string AssetName = "PokemonMMO-Saha-Rehberi.exe";
    private const string Feed = "https://api.github.com/repos/DKDodo/pokemon/releases/latest";
    private const int MaxFeedBytes = 262144;
    private static readonly HttpClient Client = CreateClient();

    public static Version Current { get; } = CurrentVersion();

    private sealed record ReleaseDocument(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("assets")] Asset[] Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string DownloadUrl);

    [GeneratedRegex(@"^v\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex StableTag();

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
        bool hasAsset = release.Assets?.Any(asset => asset.Name == AssetName
            && string.Equals(asset.DownloadUrl, expected, StringComparison.Ordinal)) == true;
        if (!hasAsset) throw new InvalidDataException("Sürümün doğrulanmış Windows EXE bağlantısı bulunamadı.");
        return new AppRelease(release.Tag, version, new Uri(expected));
    }
}
