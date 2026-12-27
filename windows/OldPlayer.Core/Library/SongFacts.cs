namespace OldPlayer.Core.Library;

/// <summary>What the song info page lists, in groups. Facts a song does not have are left out or shown as a dash.</summary>
public static class SongFacts
{
    public static IReadOnlyList<(string Heading, IReadOnlyList<(string Name, string Value)> Facts)> Of(Track t)
    {
        static string Or(string text) => text.Length > 0 ? text : "—";
        static string Db(double? v) => v is { } x ? $"{x:+0.00;-0.00;0.00} dB" : "—";
        static string Peak(double? v) => v is { } x ? $"{x:0.0000}" : "—";
        static string Day(long? ms) => ms is > 0 and var x ? DateTimeOffset.FromUnixTimeMilliseconds(x).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "—";

        var song = new List<(string, string)> { (Tr("标题", "Title"), t.DisplayTitle), (Tr("艺术家", "Artist"), t.DisplayArtist), (Tr("专辑", "Album"), t.DisplayAlbum) };
        if (t.AlbumArtist.Length > 0) song.Add((Tr("专辑艺术家", "Album artist"), t.AlbumArtist));
        if (t.Genre.Length > 0) song.Add((Tr("流派", "Genre"), t.Genre));
        if (t.Composer.Length > 0) song.Add((Tr("作曲", "Composer"), t.Composer));
        if (t.Year > 0) song.Add((Tr("年份", "Year"), t.Year.ToString()));
        if (t.TrackNo > 0) song.Add((Tr("音轨 / 碟号", "Track / disc"), $"{t.TrackNo} / {Math.Max(1, t.DiscNo)}"));

        var sound = new List<(string, string)>
        {
            (Tr("格式", "Format"), Or(t.Codec)), (Tr("采样率", "Sample rate"), t.SampleRate > 0 ? $"{t.SampleRate} Hz" : "—"), (Tr("位深", "Bit depth"), t.BitDepth > 0 ? $"{t.BitDepth} bit" : "—"),
            (Tr("声道", "Channels"), t.Channels > 0 ? t.Channels.ToString() : "—"), (Tr("码率", "Bit rate"), t.BitRate > 0 ? $"{t.BitRate} kbps" : "—"), (Tr("时长", "Length"), t.DurationText),
            (Tr("单曲增益 / 峰值", "Track gain / peak"), $"{Db(t.TrackGain)} / {Peak(t.TrackPeak)}"), (Tr("专辑增益 / 峰值", "Album gain / peak"), $"{Db(t.AlbumGain)} / {Peak(t.AlbumPeak)}"),
        };

        var listening = new List<(string, string)>
        {
            (Tr("星级", "Rating"), t.Rating > 0 ? new string('★', Math.Min(5, t.Rating)) : "—"), (Tr("播放次数", "Plays"), t.PlayCount.ToString()), (Tr("跳过次数", "Skips"), t.SkipCount.ToString()),
            (Tr("首次播放", "First played"), Day(t.FirstPlayedAt)), (Tr("上次播放", "Last played"), Day(t.LastPlayedAt)), (Tr("添加时间", "Date added"), Day(t.AddedAt)),
            (Tr("歌词偏移", "Lyric offset"), $"{t.LyricOffsetMs} ms"),
        };

        var file = new List<(string, string)>
        {
            (Tr("文件大小", "File size"), t.Size >= 1 << 20 ? $"{t.Size / 1048576.0:0.00} MB" : t.Size > 0 ? $"{t.Size / 1024.0:0} KB" : "—"), (Tr("修改时间", "Date modified"), Day(t.ModifiedAt)),
        };
        if (t.IsCue) file.Add((Tr("CUE 分轨区间", "CUE range"), $"{Track.Format(TimeSpan.FromMilliseconds(t.CueStartMs))} → {(t.CueEndMs is { } end ? Track.Format(TimeSpan.FromMilliseconds(end)) : Tr("文件结尾", "end of file"))}"));
        file.Add((Tr("路径", "Path"), t.Uri));

        var groups = new List<(string, IReadOnlyList<(string, string)>)>
        {
            (Tr("歌曲", "Song"), song), (Tr("声音", "Sound"), sound), (Tr("播放", "Listening"), listening), (Tr("文件", "File"), file),
        };
        if (t.Tags.Count > 0) groups.Add((Tr("其他标签", "Other tags"), [.. t.Tags.Items.Select(i => (i.Key, i.Value))]));
        return groups;
    }
}
