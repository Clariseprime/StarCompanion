using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private const string UpdateCompletionMarkerName = "update-complete.pending";
    private string UpdateCompletionMarkerPath => Path.Combine(AppContext.BaseDirectory, UpdateCompletionMarkerName);

    private void ShowPendingUpdateNotice()
    {
        var markerPath = UpdateCompletionMarkerPath;
        if (!File.Exists(markerPath)) return;

        var highlights = new StackPanel();
        foreach (var highlight in CurrentReleaseHighlights)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var bullet = Text("•", 15, Accent, true);
            bullet.Margin = new Thickness(0, -1, 10, 0);
            Grid.SetColumn(bullet, 0);
            row.Children.Add(bullet);
            var note = Text(highlight, 12, Secondary);
            note.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(note, 1);
            row.Children.Add(note);
            highlights.Children.Add(row);
        }

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(FleetAction("知道了", CloseFleetDialog));
        OpenFleetDialog(
            "更新完成",
            $"星伴已更新至 {CurrentVersion}",
            highlights,
            buttons,
            preferredWidth: 520,
            footerNote: "详细记录可在设置中的更新日志查看",
            titleOverline: "星伴版本更新",
            onClosed: AcknowledgeUpdateNotice);
    }

    private void AcknowledgeUpdateNotice()
    {
        try { File.Delete(UpdateCompletionMarkerPath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
