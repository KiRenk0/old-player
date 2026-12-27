using System.Windows;
using System.Windows.Input;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Views;

public partial class QueuePane
{
    private MainViewModel? _model;
    private bool _dragAttached;

    public QueuePane()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _model = (MainViewModel)DataContext;
            if (!_dragAttached) { OldPlayer.App.Controls.QueueReorder.Attach(List, _model); _dragAttached = true; }
            _model.PropertyChanged += OnModel;
            Reveal();
        };
        Unloaded += (_, _) => { if (_model != null) _model.PropertyChanged -= OnModel; };
    }

    private void OnModel(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(MainViewModel.CurrentEntry)) Reveal(); }
    private void Reveal() { if (_model?.CurrentEntry is { } e) Dispatcher.BeginInvoke(() => List.ScrollIntoView(e), System.Windows.Threading.DispatcherPriority.Background); }

    private void OnPlay(object sender, MouseButtonEventArgs e) => _model?.PlayQueueEntryCommand.Execute(List.SelectedItem);
    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Enter) _model?.PlayQueueEntryCommand.Execute(List.SelectedItem);
        else if (key == Key.Delete) _model?.RemoveQueueEntryCommand.Execute(List.SelectedItem);
        else if (Keyboard.Modifiers == ModifierKeys.Alt && List.SelectedItem is QueueEntry entry && (key is Key.Up or Key.Down)) Move(entry, key == Key.Up ? -1 : 1);
        else return;
        e.Handled = true;
    }
    private void Move(QueueEntry entry, int delta)
    {
        if (_model is null) return;
        var from = _model.Queue.IndexOf(entry);
        var to = Math.Clamp(from + delta, 0, _model.Queue.Count - 1);
        if (from < 0 || from == to) return;
        _model.Player.MoveInQueue(from, to);
        List.SelectedItem = entry;
    }
    private void OnQueueMenu(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (_model is null || List.SelectedItem is not QueueEntry entry) return;
        var menu = new System.Windows.Controls.ContextMenu();
        System.Windows.Controls.MenuItem Item(string text, Action act) { var m = new System.Windows.Controls.MenuItem { Header = text }; m.Click += (_, _) => act(); return m; }
        menu.Items.Add(Item(Tr("播放", "Play"), () => _model.PlayQueueEntryCommand.Execute(entry)));
        menu.Items.Add(Item(Tr("上移", "Move up"), () => Move(entry, -1)));
        menu.Items.Add(Item(Tr("下移", "Move down"), () => Move(entry, 1)));
        menu.Items.Add(Item(Tr("从队列移除", "Remove from queue"), () => _model.RemoveQueueEntryCommand.Execute(entry)));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(Item(Tr("清空队列", "Clear queue"), () => _model.ClearQueueCommand.Execute(null)));
        menu.IsOpen = true;
    }

    private void OnQueues(object sender, RoutedEventArgs e)
    {
        if (_model is null) return;
        var menu = SongMenu.Queues(Window.GetWindow(this), _model);
        (menu.PlacementTarget, menu.Placement) = ((UIElement)sender, System.Windows.Controls.Primitives.PlacementMode.Top);
        menu.IsOpen = true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_model is null || Prompt.Ask(Window.GetWindow(this), Tr("存为播放列表", "Save as playlist"), "") is not { } name) return;
        _model.AddToPlaylist(_model.Library.CreatePlaylist(name), _model.Queue.Select(q => q.Track).Where(t => t.Id > 0));
    }
}
