using Microsoft.UI.Xaml;

namespace Aster.App;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        // Keep the mail viewer's browser data with the rest of Aster's data, not next to the exe.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", AppPaths.WebViewData);
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
