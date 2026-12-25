using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ArchVision.Application.Services;
using ArchVision.Desktop.ViewModels;
using ArchVision.Desktop.Views;
using ArchVision.Infrastructure.Analyzers;
using ArchVision.Infrastructure.Exporters;
using ArchVision.Infrastructure.Importers;
using ArchVision.Infrastructure.Layout;

namespace ArchVision.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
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
                    new RoslynProjectAnalyzer(), new JsonGraphImporter()),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
