using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

public partial class YearReportDialog
{
    private readonly MainViewModel _model;
    private BitmapSource? _image;
    private int _year;

    public YearReportDialog(MainViewModel model)
    {
        _model = model;
        InitializeComponent();
        var years = model.Library.AvailableYears();
        var thisYear = DateTime.Now.Year;
        if (!years.Contains(thisYear)) years.Insert(0, thisYear);
        YearBox.ItemsSource = years;
        YearBox.SelectedIndex = 0;
    }

    private void OnYearChanged(object sender, SelectionChangedEventArgs e)
    {
        if (YearBox.SelectedItem is not int year) return;
        _year = year;
        var data = YearReport.Build(_model.Library, year);
        _image = YearReportRenderer.Render(data);
        Preview.Source = _image;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_image is null) return;
        var dialog = new SaveFileDialog
        {
            Title = Tr("保存听歌年报图片", "Save year-in-review image"),
            Filter = "PNG (*.png)|*.png",
            FileName = $"oldplayer-{_year}.png",
        };
        if (dialog.ShowDialog(this) != true) return;
        YearReportRenderer.SavePng(_image, dialog.FileName);
    }
}
