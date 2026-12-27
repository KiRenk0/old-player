namespace OldPlayer.Core.Library;

/// <summary>
/// Reads the tags TagLib# has no property for. Names follow TagLib's property map, which the Android version reads,
/// so a search written on one side finds the same songs on the other.
/// </summary>
internal static class ExtraTags
{
    private static readonly Dictionary<string, string> Id3Names = new()
    {
        ["TBPM"] = "BPM", ["TCOP"] = "COPYRIGHT", ["TPUB"] = "LABEL", ["TIT1"] = "CONTENTGROUP", ["GRP1"] = "GROUPING", ["TIT3"] = "SUBTITLE", ["TKEY"] = "INITIALKEY",
        ["TLAN"] = "LANGUAGE", ["TMOO"] = "MOOD", ["TEXT"] = "LYRICIST", ["TPE3"] = "CONDUCTOR", ["TPE4"] = "REMIXER", ["TSRC"] = "ISRC", ["TDRC"] = "DATE",
        ["TDOR"] = "ORIGINALDATE", ["TENC"] = "ENCODEDBY", ["TSSE"] = "ENCODING", ["TMED"] = "MEDIA", ["TSOA"] = "ALBUMSORT", ["TSOP"] = "ARTISTSORT", ["TSOT"] = "TITLESORT",
        ["TSO2"] = "ALBUMARTISTSORT", ["TCMP"] = "COMPILATION",
    };

    private static readonly Dictionary<string, string> AppleNames = new()
    {
        ["\u00a9cmt"] = "COMMENT", ["cprt"] = "COPYRIGHT", ["\u00a9grp"] = "GROUPING", ["\u00a9day"] = "DATE", ["\u00a9too"] = "ENCODING",
        ["soal"] = "ALBUMSORT", ["soar"] = "ARTISTSORT", ["sonm"] = "TITLESORT", ["soaa"] = "ALBUMARTISTSORT",
    };

    public static TagSet Read(TagLib.File file)
    {
        try { return TagSet.From(All(file).ToList()); }
        catch (Exception e) when (e is TagLib.CorruptFileException or ArgumentException or IndexOutOfRangeException or OverflowException or NullReferenceException)
        {
            return TagSet.Empty; // extras are never worth losing the song for
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> All(TagLib.File file)
    {
        static KeyValuePair<string, string> Pair(string name, string? value) => new(name, value ?? "");
        if (file.Tag.TrackCount > 0) yield return Pair("TOTALTRACKS", file.Tag.TrackCount.ToString());
        if (file.Tag.DiscCount > 0) yield return Pair("TOTALDISCS", file.Tag.DiscCount.ToString());

        if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            foreach (var frame in id3.GetFrames())
            {
                if (frame is TagLib.Id3v2.UserTextInformationFrame own) foreach (var v in own.Text) yield return Pair(own.Description ?? "", v);
                else if (frame is TagLib.Id3v2.TextInformationFrame text && Id3Names.TryGetValue(frame.FrameId.ToString(), out var name)) foreach (var v in text.Text) yield return Pair(name, v);
                else if (frame is TagLib.Id3v2.CommentsFrame { Description: null or "" } comment) yield return Pair("COMMENT", comment.Text);
            }
        if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            foreach (var name in xiph) foreach (var v in xiph.GetField(name)) yield return Pair(name, v);
        if (file.GetTag(TagLib.TagTypes.Ape) is TagLib.Ape.Tag ape)
            foreach (var name in ape)
                if (ape.GetItem(name) is { Type: TagLib.Ape.ItemType.Text } item) foreach (var v in item.ToStringArray()) yield return Pair(name, v);
        if (file.GetTag(TagLib.TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
        {
            foreach (var (box, name) in AppleNames)
                foreach (var v in apple.GetText(new TagLib.ByteVector(System.Text.Encoding.Latin1.GetBytes(box)))) yield return Pair(name, v);
            if (apple.BeatsPerMinute > 0) yield return Pair("BPM", apple.BeatsPerMinute.ToString());
            foreach (var box in apple)
            {
                // Free-form tags: a "----" box holding who defined it, its name and its values.
                if (box.BoxType.ToString(TagLib.StringType.Latin1) != "----" || box.Children is null) continue;
                var name = box.Children.OfType<TagLib.Mpeg4.AppleAdditionalInfoBox>().FirstOrDefault(b => b.BoxType.ToString(TagLib.StringType.Latin1) == "name")?.Text;
                if (name is null) continue;
                foreach (var data in box.Children.OfType<TagLib.Mpeg4.AppleDataBox>()) if (data.Text is { } v) yield return Pair(name.Trim('\0'), v);
            }
        }
        if (file.GetTag(TagLib.TagTypes.Asf) is TagLib.Asf.Tag asf)
            foreach (var d in asf.ExtendedContentDescriptionObject)
                if (d.Type == TagLib.Asf.DataType.Unicode) yield return Pair(d.Name, d.ToString());
    }
}
