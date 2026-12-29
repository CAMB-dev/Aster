using System.Collections.ObjectModel;
using Aster.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Aster.App.ViewModels;

public enum NavKind { Unified, Account, Folder }

/// <summary>A node in the account/folder tree.</summary>
public sealed partial class NavItem(NavKind kind, string label, string glyph) : ObservableObject
{
    public NavKind Kind { get; } = kind;
    public string Label { get; } = label;
    public string Glyph { get; } = glyph;
    public AccountState? Account { get; init; }
    public MailFolder? Folder { get; init; }
    public int Unread { get; init; }
    public string Badge => Unread > 0 ? Unread.ToString() : "";
    public Brush? AccentBrush => Kind == NavKind.Account ? Account?.Brush : null;
    public Visibility AccentVisibility => Kind == NavKind.Account ? Visibility.Visible : Visibility.Collapsed;
    public ObservableCollection<NavItem> Children { get; } = [];

    /// <summary>Survives tree rebuilds so expanded folders stay expanded.</summary>
    public string Key => Kind switch
    {
        NavKind.Unified => "unified",
        NavKind.Account => $"a|{Account!.Account.Id}",
        _ => $"f|{Account!.Account.Id}|{Folder!.Id}",
    };

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public static string GlyphFor(WellKnownFolder kind) => kind switch
    {
        WellKnownFolder.Inbox => "\uE715",
        WellKnownFolder.Drafts => "\uE70F",
        WellKnownFolder.Sent => "\uE724",
        WellKnownFolder.Archive => "\uE7B8",
        WellKnownFolder.Junk => "\uE7BA",
        WellKnownFolder.Deleted => "\uE74D",
        _ => "\uE8B7",
    };
}
