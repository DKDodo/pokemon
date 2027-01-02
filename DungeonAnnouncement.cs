using System.Globalization;
using System.Text.RegularExpressions;

namespace SahaRehberi;

internal sealed record DungeonEntrance(string Region, string Place)
{
    public override string ToString() => $"{Region} · {Place}";
}

internal sealed partial record DungeonAnnouncement(string Title, int Minutes, DungeonEntrance[] Entrances, string Clock)
{
    public string Locations => string.Join(" / ", Entrances.Select(entrance => entrance.ToString()));
    public string Key => $"{Clock}|{Title}|{Minutes}|{Locations}".ToUpperInvariant();

    [GeneratedRegex(@"^[ \t]*(?:(?<clock>[0-9]{2}:[0-9]{2})[ \t]+)?\[?Announcement\]?\s+Server[ \t]*[:;]\s*A\s+(?<title>[\p{L}][\p{L}\d\s'’\-]{2,54}?)\s+has\s+opened\s+for\s+(?:(?<minutes>[1-9][0-9]{0,2})\s+minutes?|one\s+hour)\s*[!:.]\s*Ask\s+a\s+Dungeon\s+Scout\s*[:;]\s*",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Opening();

    [GeneratedRegex(@"\G\s*(?<place>[\p{L}\d][\p{L}\d\s.'’&/\-]{0,79}?)(?:\s*\(\s*|\s+)(?<region>Kanto|Johto|Vi?ohto|Sinnoh|Unova)\s*\)\s*(?<separator>[,.])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Entrance();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static IReadOnlyList<DungeonAnnouncement> Read(string chat)
    {
        var announcements = new List<DungeonAnnouncement>();
        foreach (Match match in Opening().Matches(chat))
        {
            int minutes = match.Groups["minutes"].Success
                ? int.Parse(match.Groups["minutes"].Value, CultureInfo.InvariantCulture) : 60;
            if (minutes > 240) continue;

            int end = match.Index + match.Length;
            var entrances = new List<DungeonEntrance>();
            for (int i = 0; i < 4; i++)
            {
                Match entrance = Entrance().Match(chat, end);
                if (!entrance.Success) break;
                string region = entrance.Groups["region"].Value;
                // At small chat sizes OCR can merge the opening parenthesis and J into V or Vi.
                region = region.StartsWith('V') || region.StartsWith('v')
                    ? "Johto" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(region.ToLowerInvariant());
                string place = Clean(entrance.Groups["place"].Value);
                entrances.Add(new DungeonEntrance(region, place));
                if (entrance.Groups["separator"].Value == ".")
                {
                    announcements.Add(new DungeonAnnouncement(Clean(match.Groups["title"].Value), minutes,
                        entrances.Distinct().ToArray(), match.Groups["clock"].Value));
                    break;
                }
                end = entrance.Index + entrance.Length;
            }
        }
        return announcements;
    }

    private static string Clean(string value) => Spaces().Replace(value.Trim(), " ");
}

internal sealed record DungeonNotice(DungeonAnnouncement Announcement, DateTimeOffset DetectedAt);

internal sealed class DungeonAnnouncements
{
    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private bool _hasBaseline;

    public DungeonNotice? Observe(IReadOnlyList<DungeonAnnouncement> visible, DateTimeOffset now)
    {
        foreach (var key in _lastSeen.Where(pair => now - pair.Value > TimeSpan.FromHours(4)).Select(pair => pair.Key).ToArray())
            _lastSeen.Remove(key);

        DungeonAnnouncement? latest = null;
        foreach (var announcement in visible)
        {
            if (_hasBaseline && !_lastSeen.ContainsKey(announcement.Key)) latest = announcement;
            _lastSeen[announcement.Key] = now;
        }
        _hasBaseline = true;
        return latest is null ? null : new DungeonNotice(latest, now);
    }
}
