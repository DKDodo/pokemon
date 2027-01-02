using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SahaRehberi;

internal sealed record AuditItem(string Category, string Title, string Detail);
internal sealed record AuditReport(DateTimeOffset CheckedAt, string Installed, string Remote,
    string Build, string Reference, string Status, string Detail, AuditItem[] Items)
{
    public string Markdown()
    {
        var report = new StringBuilder()
            .AppendLine("# PokémonMMO · Güncelleme denetimi").AppendLine()
            .AppendLine($"- Denetim zamanı: {CheckedAt:yyyy-MM-dd HH:mm zzz}")
            .AppendLine($"- Kurulu: {Installed}")
            .AppendLine($"- Sunucu: {Remote}")
            .AppendLine($"- Rehber: {Reference}")
            .AppendLine($"- Sunucu derlemesi: {Build}").AppendLine()
            .AppendLine($"## {Status}").AppendLine().AppendLine(Detail);
        foreach (var group in Items.GroupBy(item => item.Category))
        {
            report.AppendLine().AppendLine($"### {group.Key}").AppendLine();
            foreach (var item in group) report.AppendLine($"- **{item.Title}** · {item.Detail}");
        }
        return report.ToString();
    }
}

internal sealed record PackList(string Version, string Base, string[] Patches);
internal sealed record BuildInfo(string Version, string Build);
internal sealed record FileInfoRemote(long Size, string Sha256);
internal sealed record Manifest(string Version, string Build, Dictionary<string, FileInfoRemote> Files);
internal sealed record Member(string Pack, string Name, long Offset, long Size, string Digest, uint Flags);

internal static class Audit
{
    private const string Tm = "WorldData/Gen9/tms.json";
    private const string Tuning = "WorldData/game_tuning.json";
    private const string Certificate = "Network/server_certificate.crt";
    private const string ServerName = "pokemon-mmo-server";
    private const int MaxPayload = 8_000_000;
    private static readonly Regex PatchPath = new(@"^patches/\d{4,9}\.pck$");
    private static readonly Regex BuildHash = new(@"^[a-f0-9]{64}$", RegexOptions.IgnoreCase);

    public static string Detect()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktop, "PokemonMMO");
    }

    private static string Root(string path)
    {
        path = Path.GetFullPath(path);
        return Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)).Equals("game", StringComparison.OrdinalIgnoreCase)
            ? Directory.GetParent(path)!.FullName : path;
    }

    public static string Launcher(string folder) => Path.Combine(Root(folder), "PokemonMMO.exe");

    public static string Installed(string path)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(Root(path), "game", "packs.json"));
            return JsonSerializer.Deserialize<PackList>(stream, Codec.Json)?.Version ?? "Belirsiz";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return "Bulunamadı";
        }
    }

    public static async Task<AuditReport> Run(Guide guide, string folder, CancellationToken ct)
    {
        var root = Root(folder);
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "launcher_config.json")));
        var host = config.RootElement.GetProperty("address").GetString() ?? "";
        var portValue = config.RootElement.GetProperty("port");
        var port = portValue.ValueKind == JsonValueKind.Number
            ? portValue.GetInt32() : int.Parse(portValue.GetString() ?? "");
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || port is < 1 or >= 65535)
            throw new InvalidDataException("Başlatıcının sunucu adresi geçersiz.");

        using var cert = ReadCertificate(Launcher(root));
        using var policyStore = new CertificateStore(cert);
        using var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(9),
            ConnectCallback = async (_, token) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(host, port + 1, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            }
        };
        sockets.SslOptions.CertificateChainPolicy = policyStore.Policy;
        using var client = new HttpClient(sockets) { BaseAddress = new Uri($"https://{ServerName}:{port + 1}/") };

        var versionTask = Json<BuildInfo>(client, "standalone/version", ct);
        var manifestTask = Json<Manifest>(client, "standalone/manifest.json", ct);
        var listTask = Json<PackList>(client, "standalone/file/packs.json", ct);
        await Task.WhenAll(versionTask, manifestTask, listTask);
        var latest = await versionTask;
        var manifest = await manifestTask;
        var packs = await listTask;
        if (!Version.TryParse(latest.Version, out var published) || !BuildHash.IsMatch(latest.Build)
            || latest.Build != manifest.Build || latest.Version != manifest.Version || latest.Version != packs.Version
            || packs.Patches.Length > 500 || packs.Patches.Any(path => !PatchPath.IsMatch(path)))
            throw new InvalidDataException("Sürüm, manifest ve paket listesi uyuşmuyor. Denetimi yeniden çalıştır.");

        var baseline = guide.Baseline;
        var installed = Installed(folder);
        var items = InstalledChanges(guide, installed, published);
        var status = InstalledStatus(installed, published);
        var detail = latest.Build == baseline.Build
            ? $"Sunucu derlemesi rehberin oyun verisiyle eşleşiyor ({baseline.Version})."
            : $"Sunucu derlemesi rehberin oyun verisinden farklı ({baseline.Version}). " +
              await Changes(client, manifest, packs, baseline, items, ct);

        return new AuditReport(DateTimeOffset.Now, installed, latest.Version, latest.Build, baseline.Version,
            status, detail, items.ToArray());
    }

    internal static string InstalledStatus(string installed, Version published)
    {
        if (!Version.TryParse(installed, out var local)) return "Kurulu oyun sürümü okunamadı";
        if (local < published) return "Oyun güncellemesi var";
        if (local > published) return "Kurulu oyun sürümü sunucudan yeni";
        return "Kurulu oyun sürümü sunucuyla aynı";
    }

    private static List<AuditItem> InstalledChanges(Guide guide, string installed, Version published)
    {
        var items = new List<AuditItem>();
        if (!Version.TryParse(installed, out var local)) return items;
        foreach (var release in guide.Releases.Where(release =>
                     Version.Parse(release.Version) > local && Version.Parse(release.Version) <= published))
        {
            foreach (var note in release.Notes)
            {
                var parts = note.Split(" · ", 2);
                items.Add(new AuditItem(parts.Length == 2 ? parts[0] : "Yayın notları",
                    $"{release.Version} · Yama {release.Patch}", parts[^1]));
            }
        }
        return items;
    }

    private static async Task<string> Changes(HttpClient client, Manifest manifest, PackList packs, Baseline baseline,
        List<AuditItem> items, CancellationToken ct)
    {
        var changed = manifest.Files.Where(pair => baseline.Files.GetValueOrDefault(pair.Key) != pair.Value.Sha256)
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        var removed = baseline.Files.Keys.Except(manifest.Files.Keys).Order().ToArray();
        var newPatches = packs.Patches.Skip(baseline.Packs.Length).Where(changed.Contains).ToArray();
        var prefixSame = baseline.Base == packs.Base && packs.Patches.Take(baseline.Packs.Length).SequenceEqual(baseline.Packs)
            && !baseline.Packs.Any(changed.Contains) && !baseline.Packs.Intersect(removed).Any()
            && !changed.Contains("PokemonMMO-Game.pck") && !removed.Contains("PokemonMMO-Game.pck");
        var inspected = 0;
        var detail = $"{changed.Count} yeni veya değişen, {removed.Length} kaldırılan yayın dosyası.";
        foreach (var name in removed) items.Add(new AuditItem("Yayın dosyaları", name, "Sunucu manifestinden kaldırıldı."));
        foreach (var name in changed.Except(newPatches).Order())
            items.Add(new AuditItem("Yayın dosyaları", name, "Sunucu manifestindeki dosya özeti değişti."));
        if (!prefixSame)
            return detail + " Taban veya önceki yama sırası değişti. Yeni oyun kuralları için yeniden inceleme gerekiyor.";

        var effective = new Dictionary<string, Member>(StringComparer.Ordinal);
        foreach (var patch in newPatches)
        {
            try
            {
                var directory = await ReadDirectory(client, patch, manifest.Files[patch].Size, ct);
                foreach (var row in directory) effective[row.Name] = row;
                inspected++;
            }
            catch (Exception error) when (error is IOException or HttpRequestException or InvalidDataException or OverflowException)
            {
                items.Add(new AuditItem("Yayın dosyaları", patch, "Paket dizini okunamadı. Kategori bulguları kısmi."));
            }
        }

        foreach (var row in effective.Values.Where(row => baseline.Members.GetValueOrDefault(row.Name) != row.Digest))
        {
            var category = Category(row.Name);
            if (category is null) continue;
            if (row.Name is Tuning or Tm && row.Flags == 0)
            {
                try
                {
                    await AddMetrics(client, row, baseline, items, ct);
                    continue;
                }
            catch (Exception error) when (error is IOException or HttpRequestException or JsonException or InvalidDataException
                or InvalidOperationException or KeyNotFoundException)
                {
                    items.Add(new AuditItem(category, row.Name, "Veri şeması veya bütünlüğü doğrulanamadı."));
                    continue;
                }
            }
            var note = row.Flags != 0 ? "Paket kaydı değişti. İçeriğin ayrıca incelenmesi gerekiyor."
                : "İçerik özeti değişti. Oyun içi etkisinin ayrıca doğrulanması gerekiyor.";
            items.Add(new AuditItem(category, row.Name, note));
        }
        return detail + $" {inspected}/{newPatches.Length} yeni yamanın paket dizini okundu.";
    }

    private static async Task AddMetrics(HttpClient client, Member row, Baseline baseline,
        List<AuditItem> items, CancellationToken ct)
    {
        var bytes = await Bytes(client, "standalone/file/" + row.Pack, ct, row.Offset, row.Size);
        if (!Convert.ToHexStringLower(MD5.HashData(bytes)).Equals(row.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Veri kaydı doğrulanamadı.");
        using var doc = JsonDocument.Parse(WithoutBom(bytes));
        var metrics = MetricReader.Read(row.Name, doc.RootElement);
        var count = items.Count;
        foreach (var (key, after) in metrics)
        {
            var before = baseline.Metrics.GetValueOrDefault(key);
            if (after == before) continue;
            var parts = key.Split('|', 2);
            items.Add(new AuditItem(parts[0], parts[1], $"{before ?? "Yeni kayıt"} → {after}"));
        }
        if (count == items.Count)
            items.Add(new AuditItem(Category(row.Name)!, row.Name, "Veri değişti. İzlenen değerlerde fark bulunmadı."));
    }

    private static string? Category(string name)
    {
        var path = name.ToLowerInvariant();
        if (Regex.IsMatch(path, @"(?:music|audio|sound)") || !Regex.IsMatch(path, @"\.(?:gdc|json|ready)$")) return null;
        if (Regex.IsMatch(path, @"(?:daycare|breeding|everstone)")) return "Yetiştirme";
        if (Regex.IsMatch(path, @"(?:shiny|abilit)")) return "Shiny ve Yetenek";
        if (Regex.IsMatch(path, @"(?:_tm|/tms|tutor|move)")) return "TM ve Hareket";
        if (Regex.IsMatch(path, @"(?:eggs?|hatch)")) return "Yumurtalar";
        if (Regex.IsMatch(path, @"(?:event_dungeon|dungeon_maker|dungeon_schedule|dungeon_window)")) return "Boss ve Raid";
        if (Regex.IsMatch(path, @"(?:gts|dojo|frontier|battle_tower|money|daily_rebattles|pwt|subway)")) return "Para ve BP";
        if (Regex.IsMatch(path, @"(?:boss|raid|guild|game_tuning|dark_lord)")) return "Boss ve Raid";
        if (Regex.IsMatch(path, @"(?:item|charm|shop|loot)")) return "Eşya ve Konum";
        if (Regex.IsMatch(path, @"^(?:worlddata|game|ui)/")) return "Dünya ve Görev";
        return null;
    }

    private static async Task<T> Json<T>(HttpClient client, string path, CancellationToken ct)
    {
        var bytes = await Bytes(client, path, ct);
        return JsonSerializer.Deserialize<T>(WithoutBom(bytes).Span, Codec.Json)
            ?? throw new InvalidDataException("Yayın belgesi boş.");
    }

    private static ReadOnlyMemory<byte> WithoutBom(byte[] bytes) =>
        bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? bytes.AsMemory(3) : bytes;

    private static async Task<byte[]> Bytes(HttpClient client, string path, CancellationToken ct,
        long start = 0, long length = 0)
    {
        var ranged = length != 0;
        if (length < 0 || length > MaxPayload || start < 0) throw new InvalidDataException("Dosya aralığı sınırı aşıldı.");
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptEncoding.ParseAdd("identity");
        if (ranged) request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != (ranged ? HttpStatusCode.PartialContent : HttpStatusCode.OK))
            throw new HttpRequestException($"Yayın sunucusu HTTP {(int)response.StatusCode} yanıtı verdi.");
        if (ranged && (response.Content.Headers.ContentRange?.From != start ||
                       response.Content.Headers.ContentRange?.To != start + length - 1))
            throw new InvalidDataException("Sunucunun dosya aralığı yanıtı geçersiz.");

        var limit = ranged ? length : MaxPayload;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Yayın belgesi boyut sınırını aştı.");
            output.Write(buffer, 0, read);
        }
        if (ranged && output.Length != length) throw new InvalidDataException("Sunucu eksik veri gönderdi.");
        return output.ToArray();
    }

    private static async Task<Member[]> ReadDirectory(HttpClient client, string pack, long size, CancellationToken ct)
    {
        var path = "standalone/file/" + pack;
        var header = await Bytes(client, path, ct, 0, 100);
        CheckHeader(header, 0);
        var dataStart = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(24));
        var count = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(96));
        if (dataStart is < 100 or > MaxPayload || dataStart > size || count is < 0 or > 60000)
            throw new InvalidDataException("Paket dizini sınırı geçersiz.");
        if (count == 0) return [];
        if (dataStart == 100) throw new InvalidDataException("Paket dizini eksik.");
        var bytes = await Bytes(client, path, ct, 100, dataStart - 100);
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        return Enumerable.Range(0, count).Select(_ => ReadMember(reader, pack, dataStart, size)).ToArray();
    }

    private static X509Certificate2 ReadCertificate(string launcher)
    {
        using var reader = new BinaryReader(File.OpenRead(launcher));
        var stream = reader.BaseStream;
        if (stream.Length < 112) throw new InvalidDataException("Başlatıcı dosyası eksik.");
        stream.Seek(-12, SeekOrigin.End);
        var packSize = reader.ReadInt64();
        if (reader.ReadUInt32() != 0x43504447 || packSize is < 100 || packSize > stream.Length - 12)
            throw new InvalidDataException("Başlatıcının gömülü paketi bulunamadı.");
        long start = stream.Length - 12 - packSize;
        stream.Position = start;
        var header = reader.ReadBytes(100);
        CheckHeader(header, 2);
        var dataStart = start + BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(24));
        var count = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(96));
        if (count is < 0 or > 60000 || dataStart < start + 100 || dataStart > stream.Length)
            throw new InvalidDataException("Başlatıcının paket sınırı geçersiz.");
        for (var index = 0; index < count; index++)
        {
            if (stream.Position >= dataStart) break;
            var row = ReadMember(reader, "", dataStart, stream.Length - 12);
            if (row.Name != Certificate || row.Flags != 0 || row.Size is < 1 or > 100_000) continue;
            stream.Position = row.Offset;
            return X509Certificate2.CreateFromPem(Encoding.ASCII.GetString(reader.ReadBytes((int)row.Size)));
        }
        throw new InvalidDataException("Başlatıcının yayın sertifikası bulunamadı.");
    }

    private static void CheckHeader(byte[] header, int flags)
    {
        if (header.Length != 100 || !header.AsSpan(0, 4).SequenceEqual("GDPC"u8)
            || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4)) != 2
            || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20)) != flags)
            throw new InvalidDataException("Paket biçimi bu sürümde tanınmıyor.");
    }

    private static Member ReadMember(BinaryReader reader, string pack, long dataStart, long extent)
    {
        var length = reader.ReadInt32();
        if (length is < 1 or > 16384) throw new InvalidDataException("Paket üye yolu geçersiz.");
        var name = Encoding.UTF8.GetString(reader.ReadBytes(length)).TrimEnd('\0');
        if (name.StartsWith("res://")) name = name[6..];
        var offset = reader.ReadInt64();
        var size = reader.ReadInt64();
        var digest = Convert.ToHexStringLower(reader.ReadBytes(16));
        var flags = reader.ReadUInt32();
        if (offset < 0 || size < 0 || offset > extent - dataStart || size > extent - dataStart - offset)
            throw new InvalidDataException("Paket üyesi dosya sınırını aşıyor.");
        return new Member(pack, name, dataStart + offset, size, digest, flags);
    }

    private sealed class CertificateStore : IDisposable
    {
        public X509ChainPolicy Policy { get; } = new()
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck
        };

        public CertificateStore(X509Certificate2 certificate) => Policy.CustomTrustStore.Add(certificate);
        public void Dispose() => Policy.CustomTrustStore.Clear();
    }
}

internal static class MetricReader
{
    public static Dictionary<string, string> Read(string name, JsonElement root)
    {
        var output = new Dictionary<string, string>();
        if (name.EndsWith("/tms.json"))
        {
            output["TM ve Hareket|TM kataloğundaki kayıt sayısı"] =
                root.GetProperty("tms").EnumerateObject().Count().ToString(System.Globalization.CultureInfo.InvariantCulture);
            return output;
        }

        foreach (var boss in root.GetProperty("daily_bosses").EnumerateArray())
            ReadReward(output, "Boss ve Raid", boss.GetProperty("name").GetString() ?? "", boss);
        foreach (var facility in root.GetProperty("facilities").EnumerateObject())
        {
            var title = facility.Name switch
            {
                "black_tower" => "Black Tower",
                "white_treehollow" => "White Treehollow",
                _ => facility.Name
            };
            ReadReward(output, "Para ve BP", title, facility.Value);
        }
        return output;
    }

    private static void ReadReward(Dictionary<string, string> output, string category, string name, JsonElement entry)
    {
        if (entry.TryGetProperty("rewards", out var reward) && reward.ValueKind == JsonValueKind.Object)
            output[$"{category}|{name} nakit ödülü"] = $"{Number(reward, "money_min")}–{Number(reward, "money_max")}";
        var chance = Number(entry, "egg_chance");
        if (chance == "0") chance = Number(entry, "raid_egg");
        if (chance != "0") output[$"Yumurtalar|{name} yumurta şansı"] = "%" + chance;
    }

    private static string Number(JsonElement entry, string key)
    {
        if (!entry.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number) return "0";
        return value.TryGetDecimal(out var number) ? number.ToString("G29", CultureInfo.InvariantCulture) : value.GetRawText();
    }
}
