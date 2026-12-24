using System.Windows;
using System.Windows.Input;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Views;

public partial class QueuePane
{
    private MainViewModel? _model;

    public QueuePane()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _model = (MainViewModel)DataContext;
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
        if (e.Key == Key.Enter) _model?.PlayQueueEntryCommand.Execute(List.SelectedItem);
        else if (e.Key == Key.Delete) _model?.RemoveQueueEntryCommand.Execute(List.SelectedItem);
        else return;
        e.Handled = true;
    }
    private static QueueEntry EntryOf(object sender) => (QueueEntry)((FrameworkElement)sender).DataContext;
    private void OnMenuPlay(object sender, RoutedEventArgs e) => _model?.PlayQueueEntryCommand.Execute(EntryOf(sender));
    private void OnMenuRemove(object sender, RoutedEventArgs e) => _model?.RemoveQueueEntryCommand.Execute(EntryOf(sender));

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_model is null || Prompt.Ask(Window.GetWindow(this), Tr("存为播放列表", "Save as playlist"), "") is not { } name) return;
        _model.AddToPlaylist(_model.Library.CreatePlaylist(name), _model.Queue.Select(q => q.Track).Where(t => t.Id > 0));
    }
}
