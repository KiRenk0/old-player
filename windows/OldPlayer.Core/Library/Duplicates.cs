namespace OldPlayer.Core.Library;

public sealed record DuplicateGroup(string Reason, IReadOnlyList<Track> Tracks, Track Recommended);

public static class DuplicateFinder
{
    private static readonly HashSet<string> Lossless = new(StringComparer.OrdinalIgnoreCase)
    {
        "FLAC", "ALAC", "WAV", "W64", "RF64", "AIFF", "AIF", "APE", "WV", "WAVPACK", "TTA", "TAK", "DSD", "DSF", "DFF", "SHN", "MLP", "TRUEHD"
    };

    public static List<DuplicateGroup> Find(IReadOnlyList<Track> tracks)
    {
        var groups = new List<DuplicateGroup>();
        var claimed = new HashSet<long>();

        // Group 1: same normalized title + artist and similar duration (<= 3 s).
        foreach (var bucket in tracks.Where(t => t.Title.Trim().Length > 0)
                     .GroupBy(t => $"{t.Title.Trim().ToLowerInvariant()}\u001f{t.Artist.Trim().ToLowerInvariant()}"))
        {
            var sorted = bucket.OrderBy(t => t.DurationMs).ToList();
            var cluster = new List<Track>();
            foreach (var t in sorted)
            {
                if (cluster.Count == 0 || Math.Abs(t.DurationMs - cluster[0].DurationMs) <= 3000)
                    cluster.Add(t);
                else
                {
                    EmitIfDuplicate(cluster, Tr("标题与艺术家相同", "Same title and artist"), groups, claimed);
                    cluster = [t];
                }
            }
            EmitIfDuplicate(cluster, Tr("标题与艺术家相同", "Same title and artist"), groups, claimed);
        }

        // Group 2: exact same file size and duration (<= 1 s) among remaining tracks.
        foreach (var bucket in tracks.Where(t => !claimed.Contains(t.Id) && t.Size > 0)
                     .GroupBy(t => t.Size))
        {
            var sorted = bucket.OrderBy(t => t.DurationMs).ToList();
            var cluster = new List<Track>();
            foreach (var t in sorted)
            {
                if (cluster.Count == 0 || Math.Abs(t.DurationMs - cluster[0].DurationMs) <= 1000)
                    cluster.Add(t);
                else
                {
                    EmitIfDuplicate(cluster, Tr("文件大小与时长相同", "Same size and length"), groups, claimed);
                    cluster = [t];
                }
            }
            EmitIfDuplicate(cluster, Tr("文件大小与时长相同", "Same size and length"), groups, claimed);
        }

        return groups;
    }

    private static void EmitIfDuplicate(List<Track> cluster, string reason, List<DuplicateGroup> groups, HashSet<long> claimed)
    {
        if (cluster.Select(t => t.Uri).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) return;
        var ranked = cluster.OrderByDescending(QualityScore).ToList();
        groups.Add(new DuplicateGroup(reason, ranked, ranked[0]));
        foreach (var t in ranked) claimed.Add(t.Id);
    }

    public static long QualityScore(Track t)
    {
        var lossless = Lossless.Contains(t.Codec) ? 1_000_000_000L : 0L;
        return lossless + t.BitDepth * 1_000_000L + t.SampleRate * 10L + t.BitRate * 100L + t.Rating * 10L + t.PlayCount;
    }
}
