using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SahaRehberi;

internal static class Codec
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

internal sealed record Entry(string Id, string Title, string Category, string Version,
    string Summary, string[] Details, string Terms, string Source, string? QuestKind = null, string? Region = null);

internal sealed record Release(string Version, string Patch, string Summary, string[] Notes);

internal sealed record Baseline(string Version, string Build, string Base, string[] Packs,
    Dictionary<string, string> Files, Dictionary<string, string> Members, Dictionary<string, string> Metrics);

internal sealed record Guide(Entry[] Entries, Release[] Releases, Baseline Baseline, string[] Featured)
{
    public static Guide Load()
    {
        var guide = Read<Guide>("guide.json");
        var routes = Read<Entry[]>("egg-route.json");
        var quests = Read<Entry[]>("quests.json");
        var fieldNotes = Read<Entry[]>("field-notes.json");
        var regionFarm = Read<Entry[]>("region-farm.json");
        return guide with
        {
            Entries = [.. guide.Entries, .. routes, .. quests, .. fieldNotes, .. regionFarm],
            Featured = ["region-farm", "field-notes", "egg-farm-route", .. guide.Featured]
        };
    }

    private static T Read<T>(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Rehber verisi bulunamadı. {resource}");
        return JsonSerializer.Deserialize<T>(stream, Codec.Json)
            ?? throw new InvalidDataException($"Rehber verisi okunamadı. {resource}");
    }
}

internal sealed class SearchIndex
{
    private sealed record Row(Entry Entry, string Title, string Terms, string Text, string Tight);
    private readonly Row[] _rows;

    public SearchIndex(IEnumerable<Entry> source)
    {
        _rows = source.Select(entry =>
        {
            var title = Fold(entry.Title);
            var terms = Fold(entry.Terms);
            var text = Fold(string.Join(" ", entry.Details.Prepend(entry.Summary).Prepend(terms).Prepend(title)));
            return new Row(entry, title, terms, text, text.Replace(" ", ""));
        }).ToArray();
    }

    private static readonly Regex TmNumber = new(@"^tm(?<number>\d{1,3})$");

    internal static string Fold(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (char original in value.Replace('×', 'x').Replace('ı', 'i').Replace('İ', 'I').Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(original) == UnicodeCategory.NonSpacingMark) continue;
            var clean = char.ToLowerInvariant(original);
            if (char.IsLetterOrDigit(clean)) text.Append(clean);
            else if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
        }
        return text.ToString().Trim();
    }

    private static string Query(string value)
    {
        string query = Fold(value);
        query = Regex.Replace(query, @"\btm\s+(\d+)\b", "tm$1");
        query = Regex.Replace(query, @"\bexp\s*share\b", "exp share");
        query = Regex.Replace(query, @"\b6\s*x\s*31\b", "6x31");
        return query;
    }

    public IReadOnlyList<Entry> Find(string raw, string category, string version,
        IReadOnlySet<string>? permittedIds = null, string questKind = "", string region = "")
    {
        var query = Query(raw);
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _rows
            .Where(row => (permittedIds is null || permittedIds.Contains(row.Entry.Id))
                && (category.Length == 0 || row.Entry.Category == category)
                && (version.Length == 0 || row.Entry.Version == version)
                && (questKind.Length == 0 || row.Entry.QuestKind == questKind)
                && MatchesRegion(row.Entry.Region, region))
            .Select(row => (row.Entry, Score: Rank(row, query, tokens)))
            .Where(result => result.Score >= 0)
            .OrderByDescending(result => result.Score)
            .ThenBy(result => result.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(result => result.Entry)
            .ToArray();
    }

    private static bool MatchesRegion(string? actual, string requested)
    {
        if (requested.Length == 0 || requested == actual) return true;
        if (actual is null) return false;
        if (requested == "Unova" && actual.StartsWith("Unova (", StringComparison.Ordinal)) return true;
        return actual.Split(" / ").Contains(requested, StringComparer.Ordinal);
    }

    private static int Rank(Row row, string query, string[] tokens)
    {
        if (tokens.Length == 0) return row.Entry.Id.StartsWith("sv_tm") || row.Entry.Id.StartsWith("oldtm-") ? 0 : 10;
        int score = row.Title == query ? 85 : row.Title.Contains(query) ? 45 : 0;
        if (row.Terms.Contains(query)) score += 18;
        if (row.Text.Contains(query)) score += 8;
        foreach (var token in tokens)
        {
            var tm = TmNumber.Match(token);
            if (tm.Success)
            {
                int number = int.Parse(tm.Groups["number"].Value, CultureInfo.InvariantCulture);
                var canonical = $"sv_tm{number:000}";
                if (row.Entry.Id == canonical) { score += 100; continue; }
                bool padded = tm.Groups["number"].Value.StartsWith('0');
                if (row.Entry.Id.StartsWith("oldtm-") && Regex.IsMatch(row.Terms, $@"\btm0*{number}\b"))
                {
                    score += 40;
                    continue;
                }
                if (!padded && row.Entry.Id.StartsWith("sv_tm") && Regex.IsMatch(row.Terms, $@"\btm{number}\b"))
                {
                    score += 15;
                    continue;
                }
                return -1;
            }

            bool hasToken = row.Text.Contains(token) || (token == "6x31" && row.Tight.Contains(token));
            if (!hasToken) return -1;
            score += row.Title.Contains(token) ? 10 : row.Terms.Contains(token) ? 5 : 1;
        }
        return score;
    }
}
