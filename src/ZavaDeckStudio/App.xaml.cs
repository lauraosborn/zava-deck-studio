using Microsoft.UI.Xaml;
using ZavaDeckStudio.Services;

namespace ZavaDeckStudio;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // A live demo must never crash in front of an audience.
            AppLog.Write($"Unhandled UI exception: {e.Exception}");
            e.Handled = true;
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cli = Environment.GetCommandLineArgs();
        if (cli.Any(a => a.Equals("--warmup", StringComparison.OrdinalIgnoreCase)))
        {
            // Headless preflight: load the model, build the sample decks live and record them for the
            // labelled replay safety net, then exit. GPU use needs --allow-gpu (explicit presenter consent).
            Environment.Exit(await WarmupRunner.RunAsync(cli));
            return;
        }

        MainWindow = new MainWindow();
        // "Open with Zava Deck Studio" or a path on the command line uploads that template.
        MainWindow.PendingImports.AddRange(cli.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a)));
        MainWindow.Activate();
        await MainWindow.WhenReadyAsync();
        _ = LocalAiRuntime.Instance.InitializeAsync();
    }
}
