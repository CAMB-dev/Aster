using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Aster.App.Views;

public sealed partial class SetupView : UserControl
{
    public event EventHandler<string>? Saved;

    public SetupView(string? currentClientId)
    {
        InitializeComponent();
        ClientIdBox.Text = currentClientId ?? "";
    }

    private void ClientIdBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = ClientIdBox.Text.Trim();
        var valid = Guid.TryParse(text, out _);
        SaveButton.IsEnabled = valid;
        ErrorText.Visibility = text.Length > 0 && !valid ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e) =>
        Saved?.Invoke(this, Guid.Parse(ClientIdBox.Text.Trim()).ToString());
}
