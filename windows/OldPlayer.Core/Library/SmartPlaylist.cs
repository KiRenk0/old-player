using System.Globalization;
using System.Text.Json;

namespace OldPlayer.Core.Library;

public sealed record SmartRule(string Field, string Op, string Value);

public sealed record SmartSpec(bool MatchAll, List<SmartRule> Rules, string SortBy = "", bool SortDesc = false, int Limit = 0, string Query = "")
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SmartSpec Parse(string json)
    {
        try { return JsonSerializer.Deserialize<SmartSpec>(json, Json) ?? new SmartSpec(true, []); }
        catch (JsonException) { return new SmartSpec(true, []); }
    }
}

public static class SmartPlaylistEngine
{
    private const long DayMs = 86_400_000L;

    public static readonly IReadOnlyList<(string Field, string Zh, string En, bool Numeric)> Fields =
    [
        ("rating", "星级 (0-5)", "Rating (0-5)", true),
        ("year", "年份", "Year", true),
        ("not_played_days", "未播放天数", "Days not played", true),
        ("played_days", "最近播放天数", "Played within days", true),
        ("play_count", "播放次数", "Play count", true),
        ("added_days", "添加天数", "Added within days", true),
        ("duration_sec", "时长（秒）", "Length (sec)", true),
        ("genre", "流派", "Genre", false),
        ("artist", "艺术家", "Artist", false),
        ("album", "专辑", "Album", false),
        ("title", "标题", "Title", false),
    ];

    public static readonly IReadOnlyList<(string Op, string Zh, string En)> NumericOps =
    [
        (">=", "≥", ">="), ("<=", "≤", "<="), (">", ">", ">"), ("<", "<", "<"), ("==", "=", "="), ("!=", "≠", "!="),
    ];

    public static readonly IReadOnlyList<(string Op, string Zh, string En)> TextOps =
    [
        ("contains", "包含", "contains"), ("==", "等于", "is"), ("!=", "不等于", "is not"),
    ];

    public static bool IsNumeric(string field) => Fields.Any(f => f.Field == field && f.Numeric);

    public static IReadOnlyList<Track> Evaluate(IEnumerable<Track> tracks, SmartSpec spec, long? nowMs = null)
    {
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        IEnumerable<Track> result = spec.Rules.Count == 0
            ? tracks
            : tracks.Where(t => spec.MatchAll ? spec.Rules.All(r => Matches(t, r, now)) : spec.Rules.Any(r => Matches(t, r, now)));

        var sorted = false;
        if (!string.IsNullOrWhiteSpace(spec.Query)) result = TrackQuery.Find(spec.Query, [.. result], out sorted, now);
        var names = StringComparer.CurrentCultureIgnoreCase;
        result = spec.SortBy switch
        {
            "" when sorted => result,
            "title" => spec.SortDesc ? result.OrderByDescending(t => t.DisplayTitle, names) : result.OrderBy(t => t.DisplayTitle, names),
            "artist" => spec.SortDesc ? result.OrderByDescending(t => t.DisplayArtist, names) : result.OrderBy(t => t.DisplayArtist, names),
            "year" => spec.SortDesc ? result.OrderBy(t => t.Year == 0).ThenByDescending(t => t.Year) : result.OrderBy(t => t.Year == 0).ThenBy(t => t.Year),
            "added" => spec.SortDesc ? result.OrderByDescending(t => t.AddedAt) : result.OrderBy(t => t.AddedAt),
            "plays" => spec.SortDesc ? result.OrderByDescending(t => t.PlayCount) : result.OrderBy(t => t.PlayCount),
            "rating" => spec.SortDesc ? result.OrderByDescending(t => t.Rating) : result.OrderBy(t => t.Rating),
            _ => result.OrderBy(t => t.DisplayArtist, names).ThenBy(t => t.DisplayAlbum, names).ThenBy(t => t.TrackNo),
        };
        if (spec.Limit > 0) result = result.Take(spec.Limit);
        return [.. result];
    }

    public static bool Matches(Track t, SmartRule r, long nowMs)
    {
        if (IsNumeric(r.Field))
        {
            if (!double.TryParse(r.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var target)) return false;
            return r.Field switch
            {
                "year" => r.Op is "<" or "<=" && t.Year == 0 ? false : Compare(t.Year, r.Op, target),
                "rating" => Compare(t.Rating, r.Op, target),
                "play_count" => Compare(t.PlayCount, r.Op, target),
                "duration_sec" => Compare(t.DurationMs / 1000.0, r.Op, target),
                "not_played_days" => t.LastPlayedAt is null ? r.Op is ">=" or ">" or "!=" : Compare((nowMs - t.LastPlayedAt.Value) / (double)DayMs, r.Op, target),
                "played_days" => t.LastPlayedAt is { } last && Compare((nowMs - last) / (double)DayMs, r.Op, target),
                "added_days" => Compare((nowMs - t.AddedAt) / (double)DayMs, r.Op, target),
                _ => false,
            };
        }
        var text = r.Field switch
        {
            "genre" => t.Genre,
            "artist" => t.Artist.Length > 0 ? t.Artist : t.AlbumArtist,
            "album" => t.Album,
            "title" => t.DisplayTitle,
            _ => "",
        };
        var needle = r.Value.Trim();
        return r.Op switch
        {
            "contains" => text.Contains(needle, StringComparison.CurrentCultureIgnoreCase),
            "==" => string.Equals(text.Trim(), needle, StringComparison.CurrentCultureIgnoreCase),
            "!=" => !string.Equals(text.Trim(), needle, StringComparison.CurrentCultureIgnoreCase),
            _ => false,
        };
    }

    private static bool Compare(double actual, string op, double target) => op switch
    {
        ">=" => actual >= target,
        "<=" => actual <= target,
        ">" => actual > target,
        "<" => actual < target,
        "==" => Math.Abs(actual - target) < 1e-6,
        "!=" => Math.Abs(actual - target) >= 1e-6,
        _ => false,
    };
}

public static class SmartPlaylistPresets
{
    public static IReadOnlyList<(string Zh, string En, SmartSpec Spec)> All =>
    [
        ("三十天没听过", "Not played in 30 days", new SmartSpec(true, [new("not_played_days", ">=", "30")], "added", true)),
        ("评分四星以上", "Rated 4+ stars", new SmartSpec(true, [new("rating", ">=", "4")], "rating", true)),
        ("2000 年以前", "Before 2000", new SmartSpec(true, [new("year", "<", "2000")], "year", false)),
        ("最常听", "Most played", new SmartSpec(true, [new("play_count", ">=", "5")], "plays", true, 50)),
    ];
}
