using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ArchVision.Application.Localization;
using ArchVision.Desktop.ViewModels;

namespace ArchVision.Desktop.Views;

public partial class MainWindow : Window
{
    private static FilePickerFileType JsonFile => new(Texts.Get("JsonFile")) { Patterns = ["*.json"] };

    public MainWindow()
    {
        InitializeComponent();
    }

    private string? sessionKey;

    private async void OpenReview(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || main.GetReview() is not { } review)
            return;

        var dialog = new ReviewWindow { DataContext = review };
        dialog.KeyInput.Text = sessionKey;
        await dialog.ShowDialog(this);
        sessionKey = dialog.KeyInput.Text;
    }

    private async void OpenSettings(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { CanOpen: true } viewModel)
            return;

        var dialog = new SettingsWindow();
        dialog.LanguageChanged += () =>
        {
            viewModel.RefreshLanguage();
            GraphPanel.RefreshLanguage();
        };
        await dialog.ShowDialog(this);
    }

    private async void OpenFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Texts.Get("FolderPicker"),
            });
            if (folders.FirstOrDefault() is not { } folder)
                return;
            if (folder.TryGetLocalPath() is { } path)
                await viewModel.OpenProjectAsync(path);
            else
                viewModel.Error = Texts.Get("LocalFolder");
        }
        catch (Exception error)
        {
            viewModel.Error = error.Message;
        }
    }

    private async void OpenJson(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Texts.Get("OpenGraph"),
                FileTypeFilter = [JsonFile],
                AllowMultiple = false
            });
            if (files.FirstOrDefault() is not { } file)
                return;

            await using var stream = await file.OpenReadAsync();
            await viewModel.OpenJsonAsync(stream, file.Name);
        }
        catch (Exception error)
        {
            viewModel.Error = Texts.Get("OpenFailed", error.Message);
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
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = viewModel.IsSingleGraph ? Texts.Get("SaveOne") : Texts.Get("SaveAll"),
                SuggestedFileName = "architecture.json",
                DefaultExtension = "json",
                FileTypeChoices = [JsonFile],
                ShowOverwritePrompt = true,
            });
            if (file is null)
                return;

            var json = await viewModel.GetGraphJsonAsync();
            if (json is null)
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
