using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Fluxelier.Desktop;

public sealed class App : Application
{
    public override void Initialize()
    {
        AppLog.Write("Loading application theme");
        AvaloniaXamlLoader.Load(this);
        Name = Program.ProductName;
        AppLog.Write("Application theme loaded");
    }
    public override void OnFrameworkInitializationCompleted()
    {
        AppLog.Write("Framework initialized");
        FaultGuard.Watch(Avalonia.Threading.Dispatcher.UIThread);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.StartupError is { } error)
            {
                var window = new Avalonia.Controls.Window { Title = "Fluxelier · Startup options", Width = 520, Height = 240, CanResize = false };
                var text = Ui.Text(error); text.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                window.Content = new Avalonia.Controls.Border { Padding = new Thickness(24), Child = Ui.Stack(text,
                    Ui.Text("Fluxelier.Node.exe --name \"Left screen\" --port 45777", 12), Ui.Button("Close", window.Close)) };
                desktop.MainWindow = window;
            }
            else desktop.MainWindow = Program.Benchmark is { } benchmark
                ? new PerformanceBenchmarkWindow(benchmark)
                : Program.PresentationBenchmark is { } presentation
                    ? new PresentationBenchmarkWindow(presentation)
                    : new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
