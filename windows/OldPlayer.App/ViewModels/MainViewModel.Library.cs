using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.ViewModels;

/// <summary>A heading among the playlists.</summary>
public sealed record PlaylistFolderRow(long Id, string Name, bool Open)
{
    public string Mark => Open ? "▾" : "▸";
}

/// <summary>One line of a filter column. The key is null for "all".</summary>
public sealed record FacetValue(string? Key, string Title, int Count)
{
    public override string ToString() => $"{Title}, {Count}";
}

/// <summary>A column of the filter: what it lists and what is chosen in it.</summary>
public sealed class FacetColumn(Facet facet)
{
    public Facet Facet { get; } = facet;
    public IReadOnlyList<FacetValue> Values { get; set; } = [];
    public HashSet<string> Chosen { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Searching, the further views, filters, folders of playlists and queues set aside.</summary>
public sealed partial class MainViewModel
{
    public static readonly IReadOnlyList<Section> MoreViews = [Section.Folders, Section.AlbumArtists, Section.Composers, Section.Years, Section.Decades];

    private List<Track> _shown = []; // what the rules let through
    private HashSet<string> _tagNames = [];
    private TrackQuery? _query;

    private LibraryRules Rules => Settings.Library;
    /// <summary>Includes the songs that are hidden.</summary>
    public IReadOnlyList<Track> EveryTrack => _all;
    public bool IsMoreView => MoreViews.Contains(Section);
    public string MoreViewName => IsMoreView ? SectionName(Section) : Tr("更多视图", "More views");

    public void ApplyRules(LibraryRules rules)
    {
        Settings.Library = rules;
        Settings.Save();
        OpenGroup = null;
        Reload();
    }

    // ---- search --------------------------------------------------------------------------------

    /// <summary>What is wrong with a search that has conditions; empty when it is fine.</summary>
    [ObservableProperty] private string _searchProblem = "";

    private void ReadSearch()
    {
        _query = TrackQuery.Parse(Search, _tagNames, out var error);
        SearchProblem = error ?? "";
    }

    private IEnumerable<Track> Matching(IEnumerable<Track> tracks) => SearchProblem.Length > 0 ? [] : _query is { } q ? q.Apply(tracks) : tracks.Where(Matches);

    // ---- views ---------------------------------------------------------------------------------

    private static Facet? FacetOf(Section s) => s switch
    {
        Section.Artists => Facet.Artist, Section.Genres => Facet.Genre, Section.AlbumArtists => Facet.AlbumArtist,
        Section.Composers => Facet.Composer, Section.Years => Facet.Year, Section.Decades => Facet.Decade, _ => null,
    };

    private IReadOnlyList<GroupItem> FacetGroups(Facet facet, IEnumerable<Track> from) =>
        [.. LibraryViews.Group(from, facet, Rules).Select(g => new GroupItem(LibraryViews.TitleOf(facet, g.Key), SongCount(g.Tracks.Count), InAlbumOrder(g.Tracks)))];

    private static string SongCount(int n) => Tr($"{n} 首", $"{Lang.Many(n, "song")}");

    private FolderNode? _folderRoot;
    public FolderNode FolderRoot => _folderRoot ??= FolderNode.Tree(_shown);

    public GroupItem FolderGroup(FolderNode node, GroupItem? parent = null)
    {
        var all = node.AllTracks.ToList();
        return new GroupItem(FolderLabel(node), SongCount(all.Count), all, Folder: node, Parent: parent);
    }

    /// <summary>The last step of a folded path; the whole path is in the tooltip. A network library goes by its own name.</summary>
    public string FolderLabel(FolderNode node)
    {
        if (node.Name.StartsWith("src://", StringComparison.Ordinal) && node.Name.IndexOf('/', 6) < 0)
            return Settings.Sources.Find(s => s.Id == node.Name[6..])?.Name ?? node.Name;
        var last = node.Name[(node.Name.LastIndexOf('/') + 1)..];
        return last.Length > 0 ? last : node.Name;
    }

    /// <summary>For skins that go down one folder at a time: everything below, then each folder.</summary>
    public IReadOnlyList<GroupItem> FolderGroups(GroupItem? open)
    {
        var node = open?.Folder ?? FolderRoot;
        var list = node.Folders.Select(f => FolderGroup(f, open)).ToList();
        if (open != null) list.Insert(0, new GroupItem(Tr("全部歌曲", "All Songs"), open.Subtitle, open.Tracks, Parent: open));
        return list;
    }

    private IEnumerable<Track> InFolder(FolderNode? node)
    {
        var within = node is null ? _shown : _shown.Where(node.Holds);
        return within.OrderBy(t => t.Uri, Names).ThenBy(t => t.CueStartMs);
    }

    // ---- filter --------------------------------------------------------------------------------

    private List<FacetColumn>? _filters;
    public IReadOnlyList<FacetColumn> Filters => _filters ??= [.. Settings.FilterFacets.Take(4).Select(f => new FacetColumn(f))];
    public event Action? FiltersChanged;

    private object? _songTable;
    /// <summary>Whether the skin has the pane that shows filters and groups. Elsewhere they must not change what is listed.</summary>
    public object? SongTable
    {
        get => _songTable;
        set
        {
            _songTable = value;
            if (FiltersOpen || _grouping != null) Refresh(); else OnPropertyChanged(nameof(CanFilter));
        }
    }
    private bool HasSongTable => _songTable != null;

    public bool CanFilter => HasSongTable && OpenGroup is null && (Section is Section.Songs or Section.Added or Section.Favorites or Section.Recent);
    public bool ShowsFilters => FiltersOpen && CanFilter;

    public bool FiltersOpen
    {
        get => Settings.FiltersOpen;
        set { Settings.FiltersOpen = value; Settings.Save(); OnPropertyChanged(); Refresh(); }
    }

    public void SetFilterFacets(IEnumerable<Facet> facets)
    {
        Settings.FilterFacets = [.. facets.Take(4)];
        Settings.Save();
        _filters = null;
        Refresh();
    }

    public void ChooseFilter(FacetColumn column, IEnumerable<string> keys)
    {
        column.Chosen.Clear();
        column.Chosen.UnionWith(keys);
        Refresh();
    }

    /// <summary>Each column lists what the columns before it leave.</summary>
    private IReadOnlyList<Track> Filtered(IReadOnlyList<Track> tracks)
    {
        if (!ShowsFilters) return tracks;
        foreach (var column in Filters)
        {
            var groups = LibraryViews.Group(tracks, column.Facet, Rules);
            column.Chosen.IntersectWith(groups.Select(g => g.Key));
            column.Values = [new FacetValue(null, Tr($"全部（{groups.Count}）", $"All ({groups.Count})"), tracks.Count), .. groups.Select(g => new FacetValue(g.Key, LibraryViews.TitleOf(column.Facet, g.Key), g.Tracks.Count))];
            tracks = LibraryViews.Narrow(tracks, new Dictionary<Facet, IReadOnlyCollection<string>> { [column.Facet] = column.Chosen }, Rules);
        }
        return tracks;
    }

    // ---- order and grouping of the song list ---------------------------------------------------

    private (string Title, TitleFormat Format)? _sortBy;

    /// <summary>Sorts by the text of a column. A second time turns the order round, a third time ends it.</summary>
    public void SetSort(string title, string pattern)
    {
        if (_sortBy?.Title == title)
        {
            if (SortDescending) { SetSort(SongSort.Default); return; }
            SortDescending = true;
        }
        else (_sortBy, Sort, SortDescending) = ((title, TitleFormat.Parse(pattern)), SongSort.Default, false);
        OnPropertyChanged(nameof(SortLabel));
        Refresh();
    }

    private TitleFormat? _grouping;

    /// <summary>A pattern whose text heads each group of the song list; empty for none.</summary>
    public string SongGrouping
    {
        get => Settings.SongGrouping;
        set
        {
            _grouping = value.Length > 0 ? TitleFormat.Parse(value) : null; // throws before anything is stored
            Settings.SongGrouping = value;
            Settings.Save();
            Refresh();
        }
    }

    /// <summary>One open album is a group by itself.</summary>
    public bool GroupsSongs => HasSongTable && _grouping != null && Section != Section.Queue && !(OpenGroup != null && Section == Section.Albums);
    public string SongGroupOf(Track t) => _grouping?.Apply(t) is { Length: > 0 } text ? text : Tr("（无）", "(none)");

    private void ReadGrouping()
    {
        try { _grouping = Settings.SongGrouping.Length > 0 ? TitleFormat.Parse(Settings.SongGrouping) : null; }
        catch (FormatException) { _grouping = null; }
    }

    /// <summary>Brings the songs of a group together, so that they play in the order they are shown.</summary>
    private IReadOnlyList<Track> Together(IReadOnlyList<Track> tracks) => GroupsSongs ? [.. tracks.GroupBy(SongGroupOf).SelectMany(g => g)] : tracks;

    // ---- folders of playlists ------------------------------------------------------------------

    [ObservableProperty] private IReadOnlyList<object> _playlistRows = [];

    public bool ShowsPlaylistTabs => Settings.PlaylistTabs && Section == Section.Playlists;

    private void RefreshPlaylists()
    {
        Playlists = GroupsOf(Section.Playlists, _shown);
        var rows = new List<object>();
        foreach (var f in Library.PlaylistFolders())
        {
            var open = !Settings.ClosedPlaylistFolders.Contains(f.Id);
            rows.Add(new PlaylistFolderRow(f.Id, f.Name, open));
            if (open) rows.AddRange(Playlists.Where(p => p.FolderId == f.Id));
        }
        rows.AddRange(Playlists.Where(p => p.FolderId is null));
        PlaylistRows = rows;
    }

    public void ToggleFolder(PlaylistFolderRow row)
    {
        if (!Settings.ClosedPlaylistFolders.Remove(row.Id)) Settings.ClosedPlaylistFolders.Add(row.Id);
        Settings.Save();
        RefreshPlaylists();
    }

    public void MovePlaylist(GroupItem list, long? folder)
    {
        Library.MovePlaylist(list.IsSmart ? list.SmartPlaylistId : list.PlaylistId, list.IsSmart, folder);
        InvalidatePlaylists();
        RefreshPlaylists();
    }

    // ---- queues set aside ----------------------------------------------------------------------

    public IReadOnlyList<SavedQueue> SavedQueues => Library.SavedQueues();

    private void KeepQueue(long id)
    {
        var queue = Player.Queue.Where(q => q.Track.Id > 0).ToList();
        Library.SaveQueue(id, queue.Select(q => q.Track.Id), queue.IndexOf(Player.CurrentEntry!), (long)Player.Position.TotalMilliseconds);
    }

    /// <summary>The queue in use stays under its name; one without a name gets one, so that nothing is lost.</summary>
    private void SetQueueAside()
    {
        if (Settings.QueueSlot > 0 && SavedQueues.Any(q => q.Id == Settings.QueueSlot)) KeepQueue(Settings.QueueSlot);
        else if (Player.Queue.Any(q => q.Track.Id > 0)) KeepQueue(Library.CreateQueue(Tr("原来的队列", "Earlier queue")));
    }

    public void OpenQueue(long id)
    {
        if (id == Settings.QueueSlot) return;
        SetQueueAside();
        if (SavedQueues.FirstOrDefault(q => q.Id == id) is not { } to) return;
        var byId = _all.ToDictionary(t => t.Id);
        // Songs that are gone move the place in the queue.
        var index = to.Index < 0 || !byId.ContainsKey(to.TrackIds.ElementAtOrDefault(to.Index)) ? 0 : to.TrackIds.Take(to.Index).Count(byId.ContainsKey);
        Settings.QueueSlot = id;
        Player.SwitchQueue(to.TrackIds.Where(byId.ContainsKey).Select(i => byId[i]), index, TimeSpan.FromMilliseconds(to.PositionMs));
        SaveState();
    }

    /// <summary>An empty queue, or one that starts as a copy of the one in use.</summary>
    public void NewQueue(string name, bool copy)
    {
        if (copy)
        {
            if (Settings.QueueSlot > 0) KeepQueue(Settings.QueueSlot);
            Settings.QueueSlot = Library.CreateQueue(name);
            KeepQueue(Settings.QueueSlot);
            Settings.Save();
        }
        else OpenQueue(Library.CreateQueue(name));
    }

    /// <summary>What is playing goes on; it only has no name any more.</summary>
    public void DeleteQueue(long id)
    {
        Library.DeleteQueue(id);
        if (Settings.QueueSlot == id) Settings.QueueSlot = 0;
        Settings.Save();
    }
}
