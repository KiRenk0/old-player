using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace OldPlayer.App.Dialogs;

public partial class ErrorLogDialog
{
    public ErrorLogDialog()
    {
        InitializeComponent();
        Refresh();
    }

    private void Refresh()
    {
        var content = ErrorLog.ReadAll();
        LogText.Text = string.IsNullOrWhiteSpace(content) ? Tr("暂无错误记录。", "No errors recorded yet.") : content;
        LogText.ScrollToEnd();
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = Tr("导出错误日志", "Export error log"),
            Filter = "Log (*.log;*.txt)|*.log;*.txt",
            FileName = $"oldplayer-error-{DateTime.Now:yyyyMMdd}.log",
        };
        if (dialog.ShowDialog(this) != true) return;
        File.WriteAllText(dialog.FileName, ErrorLog.ReadAll());
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var content = ErrorLog.ReadAll();
        if (content.Length > 0) Clipboard.SetText(content);
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Tr("清空本地错误日志？", "Clear the local error log?"), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        ErrorLog.Clear();
        Refresh();
    }
}
