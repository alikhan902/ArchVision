using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ArchVision.Application.Localization;
using ArchVision.Desktop.ViewModels;

namespace ArchVision.Desktop.Views;

public partial class ReviewWindow : Window
{
    private readonly string? environmentKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
    private bool closeRequested;

    public ReviewWindow()
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(environmentKey))
            KeyInput.PlaceholderText = Texts.Get("AiEnvKey");
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        await PrepareAsync();
    }

    private async void Retry(object? sender, RoutedEventArgs args) => await PrepareAsync();

    private async Task PrepareAsync()
    {
        if (DataContext is ReviewViewModel review)
        {
            await review.PrepareAsync();
            if (closeRequested)
                Close();
        }
    }

    private async void Send(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ReviewViewModel review)
            return;
        var key = string.IsNullOrWhiteSpace(KeyInput.Text) ? environmentKey : KeyInput.Text;
        if (await review.SendAsync(key))
            Tabs.SelectedIndex = 0;
        if (closeRequested)
            Close();
    }

    private void Cancel(object? sender, RoutedEventArgs args) => (DataContext as ReviewViewModel)?.Cancel();

    private void CloseReview(object? sender, RoutedEventArgs args) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Keep the owner modal until any local workspace operation has stopped.
        if (DataContext is ReviewViewModel { Busy: true } review)
        {
            closeRequested = true;
            e.Cancel = true;
            review.Cancel();
        }
        base.OnClosing(e);
    }
}
