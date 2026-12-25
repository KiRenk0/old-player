using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Controls;

/// <summary>Enables drag-to-reorder on a queue ListBox without interfering with file drops.</summary>
public static class QueueReorder
{
    private const string Format = "OldPlayer.QueueEntry";

    public static void Attach(ListBox list, MainViewModel model)
    {
        Point? start = null;
        QueueEntry? dragging = null;
        ListBoxItem? marked = null;
        Thickness savedBorder = default;
        Brush? savedBrush = null;

        void ClearMark()
        {
            if (marked is null) return;
            marked.BorderThickness = savedBorder;
            marked.BorderBrush = savedBrush;
            marked = null;
        }

        ListBoxItem? ItemAt(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is ListBoxItem item) return item;
                source = VisualTreeHelper.GetParent(source);
            }
            return null;
        }

        list.AllowDrop = true;
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (ItemAt(e.OriginalSource as DependencyObject)?.DataContext is QueueEntry entry)
            {
                start = e.GetPosition(list);
                dragging = entry;
            }
            else { start = null; dragging = null; }
        };
        list.PreviewMouseLeftButtonUp += (_, _) => { start = null; dragging = null; };
        list.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || start is not { } origin || dragging is not { } entry) return;
            var pos = e.GetPosition(list);
            if (Math.Abs(pos.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            dragging = null;
            var data = new DataObject(Format, entry);
            DragDrop.DoDragDrop(list, data, DragDropEffects.Move);
            ClearMark();
        };
        list.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(Format)) return; // let file drops bubble up to SkinWindow
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
            var hit = list.InputHitTest(e.GetPosition(list)) as DependencyObject;
            var item = ItemAt(hit);
            if (item is null) { ClearMark(); return; }
            var above = e.GetPosition(item).Y < item.ActualHeight / 2;
            var thickness = above ? new Thickness(0, 2, 0, 0) : new Thickness(0, 0, 0, 2);
            if (!ReferenceEquals(marked, item))
            {
                ClearMark();
                marked = item;
                savedBorder = item.BorderThickness;
                savedBrush = item.BorderBrush;
            }
            item.BorderThickness = thickness;
            item.SetResourceReference(Control.BorderBrushProperty, "Accent");
        };
        list.DragLeave += (_, e) =>
        {
            if (!e.Data.GetDataPresent(Format)) return;
            ClearMark();
        };
        list.Drop += (_, e) =>
        {
            if (!e.Data.GetDataPresent(Format)) return;
            e.Handled = true;
            var entry = e.Data.GetData(Format) as QueueEntry;
            var hit = list.InputHitTest(e.GetPosition(list)) as DependencyObject;
            var item = ItemAt(hit);
            ClearMark();
            if (entry is null) return;
            var from = model.Queue.IndexOf(entry);
            if (from < 0) return;
            int to;
            if (item?.DataContext is QueueEntry target)
            {
                var targetIndex = model.Queue.IndexOf(target);
                var above = e.GetPosition(item).Y < item.ActualHeight / 2;
                to = targetIndex + (above ? 0 : 1);
                if (from < to) to--;
            }
            else to = model.Queue.Count - 1;
            to = Math.Clamp(to, 0, model.Queue.Count - 1);
            if (from == to) return;
            model.Player.MoveInQueue(from, to);
            list.SelectedItem = entry;
        };
    }
}
