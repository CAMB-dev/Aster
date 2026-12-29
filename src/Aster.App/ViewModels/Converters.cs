using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace Aster.App.ViewModels;

/// <summary>x:Bind functions that turn view-model values into UI values, so view models stay free of
/// WinUI types.</summary>
public static class Converters
{
    public static bool Not(bool value) => !value;

    public static Visibility CollapsedIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static SolidColorBrush ToBrush(Color color) => new(color);

    /// <summary>Unread messages are bold.</summary>
    public static FontWeight ReadWeight(bool isRead) => isRead ? FontWeights.Normal : FontWeights.SemiBold;
}
