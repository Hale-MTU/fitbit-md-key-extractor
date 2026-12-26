using System;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Extractor.Desktop.ViewModels;
using Extractor.Desktop.Views;
using Extractor.Host;

namespace Extractor.Desktop;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var host = HostPlatform.Current;
            var options = ExtractorOptions.FromEnvironment(host, Environment.GetEnvironmentVariable);
            var window = new MainWindow();
            var engine = new Engine(options, host, new ProcessRunner(), new HttpClient());
            window.DataContext = new MainViewModel(new StepContext(engine, new WindowShell(window)));
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
