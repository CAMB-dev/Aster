using Aster.App.ViewModels;
using Aster.App.Views;
using Aster.Outlook;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Aster.App;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(1440, 900));
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.OutlookClientId)) ShowSetup();
        else await ShowMailAsync();
    }

    private void ShowSetup()
    {
        var setup = new SetupView(_settings.OutlookClientId);
        setup.Saved += async (_, clientId) =>
        {
            _settings.OutlookClientId = clientId;
            try
            {
                _settings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                setup.ShowError($"Couldn't save the setting to {AppPaths.SettingsFile}: {ex.Message}");
                return;
            }
            await ShowMailAsync();
        };
        Host.Content = setup;
    }

    /// <summary>Shows an unexpected error wherever the user is looking.</summary>
    public void ReportError(Exception ex)
    {
        var message = $"Something went wrong: {ex.Message} (details in {ErrorLog.FilePath})";
        switch (Host.Content)
        {
            case MailView mail:
                mail.ViewModel.ErrorMessage = message;
                break;
            case SetupView setup:
                setup.ShowError(message);
                break;
        }
    }

    private async Task ShowMailAsync()
    {
        try
        {
            var provider = await OutlookProvider.CreateAsync(new OutlookOptions(_settings.OutlookClientId!, AppPaths.Root));
            var viewModel = new MailViewModel(provider);
            var view = new MailView(viewModel);
            view.SetupRequested += (_, _) => ShowSetup();
            Host.Content = view;
            await viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            Host.Content = new TextBlock
            {
                Text = $"Aster couldn't start: {ex.Message}",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24),
            };
        }
    }
}
