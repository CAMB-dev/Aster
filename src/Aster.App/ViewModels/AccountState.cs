using Aster.Core;
using Windows.UI;

namespace Aster.App.ViewModels;

/// <summary>A signed-in account, its mailbox and what we know about its folders.</summary>
public sealed class AccountState(MailAccount account, IMailbox mailbox, Color color)
{
    public MailAccount Account { get; set; } = account;
    public IMailbox Mailbox { get; } = mailbox;
    /// <summary>Identifies the account in lists; the view turns it into a brush.</summary>
    public Color Color { get; } = color;
    public IReadOnlyList<MailFolder> Folders { get; set; } = [];

    public MailFolder Inbox =>
        Folders.FirstOrDefault(f => f.Kind == WellKnownFolder.Inbox)
        ?? new MailFolder(Mailbox.InboxFolderId, "Inbox", WellKnownFolder.Inbox, 0, 0, []);

    /// <summary>All folders depth-first, for menus.</summary>
    public IEnumerable<(MailFolder Folder, int Depth)> FlatFolders() => Flatten(Folders, 0);

    private static IEnumerable<(MailFolder, int)> Flatten(IEnumerable<MailFolder> folders, int depth) =>
        folders.SelectMany(f => new[] { (f, depth) }.Concat(Flatten(f.Children, depth + 1)));
}
