using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ArchVision.Desktop.ViewModels;

namespace ArchVision.Desktop.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType ProjectFile = new("C# project") { Patterns = ["*.csproj"] };
    private static readonly FilePickerFileType JsonFile = new("JSON file") { Patterns = ["*.json"] };

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void OpenProject(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open C# project",
                FileTypeFilter = [ProjectFile],
            });
            if (files.FirstOrDefault() is not { } file)
                return;

            var path = file.TryGetLocalPath();
            if (path is null)
            {
                viewModel.Error = "Choose a project from a local folder.";
                return;
            }

            await viewModel.OpenProjectAsync(path);
        }
        catch (Exception error)
        {
            viewModel.Error = error.Message;
        }
    }

    private async void OpenFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Open project folder",
            });
            if (folders.FirstOrDefault() is not { } folder)
                return;
            if (folder.TryGetLocalPath() is { } path)
                await viewModel.OpenProjectAsync(path);
            else
                viewModel.Error = "Choose a local folder.";
        }
        catch (Exception error)
        {
            viewModel.Error = error.Message;
        }
    }

    private void CancelAnalysis(object? sender, RoutedEventArgs args)
    {
        (DataContext as MainViewModel)?.CancelAnalysis();
    }

    private async void ExportGraph(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel || viewModel.Graph is null)
            return;

        try
        {
            var json = viewModel.GetGraphJson();
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export graph",
                SuggestedFileName = "architecture.json",
                DefaultExtension = "json",
                FileTypeChoices = [JsonFile],
                ShowOverwritePrompt = true,
            });
            if (file is null || json is null)
                return;

            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek)
                stream.SetLength(0);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(json);
            viewModel.Error = null;
        }
        catch (Exception error)
        {
            viewModel.Error = error.Message;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as MainViewModel)?.CancelAnalysis();
        base.OnClosed(e);
    }
}
