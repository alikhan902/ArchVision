using System;
using System.Net.Http;
using ArchVision.Infrastructure.AI;
using System.Globalization;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ArchVision.Application.Localization;
using ArchVision.Application.Services;
using ArchVision.Desktop.ViewModels;
using ArchVision.Desktop.Views;
using ArchVision.Infrastructure.Analyzers;
using ArchVision.Infrastructure.Exporters;
using ArchVision.Infrastructure.Importers;
using ArchVision.Infrastructure.Layout;
using Avalonia.Styling;

namespace ArchVision.Desktop;

public partial class App : Avalonia.Application
{
    private static readonly HttpClient RouterClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(2),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    public AppSettings Settings { get; private set; } = new();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ApplySettings(AppSettings.Load());
    }

    internal void ApplySettings(AppSettings settings)
    {
        Settings = settings;
        RequestedThemeVariant = settings.Theme switch
        {
            AppTheme.Dark => ThemeVariant.Dark,
            AppTheme.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
        Texts.Culture = CultureInfo.GetCultureInfo(settings.Language == InterfaceLanguage.English ? "en-US" : "ru-RU");
        foreach (var (key, value) in Texts.UiStrings())
            Resources[key] = value;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(
                    new GraphService(new MsBuildProjectAnalyzer()),
                    new VisualizationService(new LayeredGraphLayoutService()),
                    new JsonExporter(),
                    new RoslynProjectAnalyzer(), new JsonGraphImporter(),
                    new OpenRouterReviewer(RouterClient, Environment.GetEnvironmentVariable("OPENROUTER_MODEL"))),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
