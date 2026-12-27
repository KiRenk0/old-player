using System.IO;
using OldPlayer.App.Views;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.ViewModels;

/// <summary>How lyrics look, and lyrics the listener edits.</summary>
public sealed partial class MainViewModel
{
    public LyricLook LyricLook => Settings.LyricLook with { Translation = ShowTranslation, Roman = ShowReading };

    public void SetLyricLook(LyricLook look)
    {
        Settings.LyricLook = look;
        (ShowReading, ShowTranslation) = (look.Roman, look.Translation);
        Settings.Save();
        DesktopLyrics.Update(this);
        TaskbarLyrics.Update(this);
    }

    public bool HasOwnLyrics(Track t) => t.Id > 0 && Library.OwnLyrics(t.Id) != null;

    /// <summary>The lyrics being shown, with the listener's shift worked into their times.</summary>
    public LyricEditor EditLyrics()
    {
        var e = new LyricEditor(Lyrics);
        if (Lyrics.Synced && LyricOffsetMs != 0) e.MoveAll(-LyricOffsetMs);
        return new LyricEditor(e.Document());
    }

    private static string Lrc(Track t, LyricDocument d) => LyricWriter.Lrc(d, true, [("ti", t.Title), ("ar", t.Artist), ("al", t.Album)]);

    /// <summary>Keeps them in the library. No file is touched.</summary>
    public void SaveLyrics(Track t, LyricDocument d)
    {
        if (t.Id <= 0) return;
        Library.SetOwnLyrics(t.Id, Lrc(t, d));
        LyricsChanged(t);
        ShowMessage(Tr("歌词已保存在曲库里", "Lyrics saved in the library"));
    }

    /// <summary>Back to the lyrics of the file, of a plugin or from the net.</summary>
    public void DropOwnLyrics(Track t)
    {
        Library.DeleteOwnLyrics(t.Id);
        LyricsChanged(t);
        ShowMessage(Tr("已恢复原来的歌词", "Back to the original lyrics"));
    }

    private void LyricsChanged(Track t)
    {
        if (Current?.Id != t.Id) { Library.SetLyricOffset(t.Id, 0); return; }
        SetLyricOffset(0);
        ReloadLyrics();
    }

    public static string LyricFile(Track t) => t.IsNetwork ? string.Concat($"{t.DisplayArtist} - {t.DisplayTitle}".Split(Path.GetInvalidFileNameChars())) + ".lrc"
        : t.IsCue ? Path.Combine(Path.GetDirectoryName(t.Uri)!, string.Concat(t.DisplayTitle.Split(Path.GetInvalidFileNameChars())) + ".lrc") : Path.ChangeExtension(t.Uri, ".lrc");

    public void ExportLyrics(Track t, LyricDocument d, string path)
    {
        try
        {
            var text = Lrc(t, d);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (LyricParser.Parse(File.ReadAllText(tmp)).Lines.Count != d.Lines.Count) throw new IOException(Tr("写出的歌词不完整", "The lyrics were not written completely"));
            File.Move(tmp, path, true);
            ShowMessage(Tr($"已导出到 {Path.GetFileName(path)}", $"Exported to {Path.GetFileName(path)}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("lyrics", e.Message, e);
            ShowMessage(Tr($"导出失败：{e.Message}", $"Export failed: {e.Message}"));
        }
    }

    /// <summary>Null when it went well. A song that is playing keeps its file busy.</summary>
    public async Task<string?> TagLyricsAsync(Track t, LyricDocument d)
    {
        try
        {
            await Task.Run(() => TagService.Write(t.Uri, new TagEdit { Lyrics = Lrc(t, d) }));
            AfterTagEdit([t.Uri]);
            return null;
        }
        catch (Exception x) // the file is as it was
        {
            ErrorLog.Write("lyrics", x.Message, x);
            return (x.HResult & 0xFFFF) is 32 or 33 or 1175 ? Tr("文件正被占用，请先停止播放这首歌", "The file is in use; stop the song first") : x.Message;
        }
    }

    public void SetTaskbarLyrics(bool on, bool? right = null)
    {
        (Settings.TaskbarLyrics, Settings.TaskbarLyricsRight) = (on, right ?? Settings.TaskbarLyricsRight);
        Settings.Save();
        TaskbarLyrics.Update(this);
    }

    /// <summary>Where the lyrics are now, in their own time.</summary>
    public int LyricMs => (int)Player.Position.TotalMilliseconds + LyricOffsetMs;

    /// <summary>Words light up one by one when the lyrics time them, or while singing.</summary>
    public bool LightsWords(LyricLine line) => line.HasWords || SingEnabled;

    public bool IsStopped => Player.Engine.State == PlaybackState.Stopped;
}
