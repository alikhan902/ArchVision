using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ArchVision.Desktop.Views;

public partial class SettingsWindow : Window
{
    public event Action? LanguageChanged;

    public SettingsWindow()
    {
        InitializeComponent();
        var app = (App)App.Current!;
        LanguagePicker.SelectedIndex = (int)app.Settings.Language;
        ThemePicker.SelectedIndex = (int)app.Settings.Theme;
        LanguagePicker.SelectionChanged += SelectionChanged;
        ThemePicker.SelectionChanged += SelectionChanged;
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (LanguagePicker.SelectedIndex < 0 || ThemePicker.SelectedIndex < 0)
            return;

        var app = (App)App.Current!;
        var settings = new AppSettings((InterfaceLanguage)LanguagePicker.SelectedIndex, (AppTheme)ThemePicker.SelectedIndex);
        var languageChanged = settings.Language != app.Settings.Language;
        app.ApplySettings(settings);
        if (languageChanged)
            LanguageChanged?.Invoke();
        SaveError.IsVisible = !settings.TrySave();
    }

    private void Done(object? sender, RoutedEventArgs args) => Close();
}
