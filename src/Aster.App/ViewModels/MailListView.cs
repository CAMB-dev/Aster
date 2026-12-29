namespace Aster.App.ViewModels;

/// <summary>What the message list is showing.</summary>
public abstract record MailListView(string Title)
{
    /// <summary>Identifies the list for caching, so switching back shows it instantly.</summary>
    public abstract string Key { get; }
}

public sealed record UnifiedInboxView() : MailListView("All inboxes")
{
    public override string Key => "unified";
}

public sealed record FolderView(AccountState Account, Aster.Core.MailFolder Folder)
    : MailListView($"{Folder.Name} · {Account.Account.Address}")
{
    public override string Key => $"folder|{Account.Account.Id}|{Folder.Id}";
}

/// <summary>Search in one account, or in all of them when <paramref name="Scope"/> is null.</summary>
public sealed record SearchView(string Query, AccountState? Scope)
    : MailListView(Scope is null ? $"Search \"{Query}\" in all accounts" : $"Search \"{Query}\" in {Scope.Account.Address}")
{
    public override string Key => $"search|{Scope?.Account.Id}|{Query}";
}
