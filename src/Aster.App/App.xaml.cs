using Microsoft.UI.Xaml;

namespace Aster.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        // Keep the mail viewer's browser data with the rest of Aster's data, not next to the exe.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", AppPaths.WebViewData);
        InitializeComponent();

        // Last line of defence for event handlers (async void) and fire-and-forget tasks: report the
        // problem and keep running rather than lose the window, and whatever the user was typing.
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            ErrorLog.Write(e.Exception);
            _window?.ReportError(e.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            ErrorLog.Write(e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
