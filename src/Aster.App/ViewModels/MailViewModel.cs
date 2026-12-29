using System.Collections.ObjectModel;
using Aster.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI;

namespace Aster.App.ViewModels;

/// <summary>
/// The mail screen: accounts and folders, the current message list, and the open message.
/// Lists are cached per view so switching accounts is instant; a fresh copy then loads in the background.
/// All members are used from the UI thread.
/// </summary>
public sealed partial class MailViewModel(IMailProvider provider) : ObservableObject
{
    private const int PageSize = 30;

    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 0x00, 0x78, 0xD4), Color.FromArgb(255, 0xC2, 0x39, 0xB3),
        Color.FromArgb(255, 0x00, 0xB2, 0x94), Color.FromArgb(255, 0xFF, 0x8C, 0x00),
        Color.FromArgb(255, 0xE8, 0x11, 0x23), Color.FromArgb(255, 0x6B, 0x69, 0xD6),
        Color.FromArgb(255, 0x49, 0x82, 0x05), Color.FromArgb(255, 0x8E, 0x56, 0x2E),
    ];

    private sealed class ListState(MergedMailFeed feed)
    {
        public MergedMailFeed Feed { get; } = feed;
        public List<MessageItemViewModel> Items { get; } = [];
        public int ReportedFailures { get; set; }
    }

    private readonly Dictionary<string, ListState> _lists = [];
    private CancellationTokenSource? _listCts, _detailCts, _signInCts;
    private MailListView? _lastBrowseView;
    private string? _detailKey;
    private bool _replacingMessages;

    public ObservableCollection<AccountState> Accounts { get; } = [];
    public ObservableCollection<NavItem> Nav { get; } = [];
    public ObservableCollection<MessageItemViewModel> Messages { get; } = [];

    public MailListView CurrentView { get; private set; } = new UnifiedInboxView();

    [ObservableProperty] public partial string Title { get; set; } = "All inboxes";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasMore { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; } = "";
    [ObservableProperty] public partial MessageItemViewModel? SelectedMessage { get; set; }
    [ObservableProperty] public partial MailDetail? CurrentDetail { get; set; }
    [ObservableProperty] public partial bool IsDetailLoading { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }
    public bool HasError => ErrorMessage is not null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSignInNeeded), nameof(SignInNeededText))]
    public partial AccountState? SignInNeeded { get; set; }
    public bool HasSignInNeeded => SignInNeeded is not null;
    public string SignInNeededText => SignInNeeded is null ? "" : $"{SignInNeeded.Account.Address} needs you to sign in again.";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSigningIn))]
    public partial string? SignInStatus { get; set; }
    public bool IsSigningIn => SignInStatus is not null;

    // ---- Startup and accounts -------------------------------------------------------------

    public async Task InitializeAsync()
    {
        try
        {
            foreach (var account in await provider.GetAccountsAsync()) AddAccountState(account);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        RebuildNav();
        await Task.WhenAll(ShowAsync(new UnifiedInboxView()), LoadAllFoldersAsync());
    }

    public async Task AddAccountAsync()
    {
        var ct = Restart(ref _signInCts);
        SignInStatus = "Finish signing in in your browser. Aster continues by itself when you're done.";
        try
        {
            var account = await provider.SignInAsync(ct);
            var state = Accounts.FirstOrDefault(a => a.Account.Id == account.Id) ?? AddAccountState(account);
            await AfterSignInAsync(state);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        finally
        {
            SignInStatus = null;
        }
    }

    public async Task ReauthenticateAsync(AccountState state)
    {
        var ct = Restart(ref _signInCts);
        SignInStatus = $"Sign in as {state.Account.Address} in your browser.";
        try
        {
            var account = await provider.ReauthenticateAsync(state.Account, ct);
            if (account.Id == state.Account.Id)
            {
                state.Account = account;
                await AfterSignInAsync(state);
            }
            else
            {
                // They picked a different account in the browser: add it rather than relabel this one,
                // whose mailbox still belongs to the original account.
                var other = Accounts.FirstOrDefault(a => a.Account.Id == account.Id) ?? AddAccountState(account);
                await AfterSignInAsync(other);
            }
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        finally
        {
            SignInStatus = null;
        }
    }

    public void CancelSignIn() => _signInCts?.Cancel();

    private async Task AfterSignInAsync(AccountState state)
    {
        if (SignInNeeded == state) SignInNeeded = null;
        ErrorMessage = null;
        _lists.Clear();
        await LoadFoldersAsync(state);
        RebuildNav();
        await ShowAsync(new FolderView(state, state.Inbox));
    }

    public async Task SignOutAsync(AccountState state)
    {
        try
        {
            await provider.SignOutAsync(state.Account);
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return;
        }
        Accounts.Remove(state);
        if (SignInNeeded == state) SignInNeeded = null;
        _lists.Clear();
        RebuildNav();
        var usesAccount = CurrentView switch
        {
            FolderView f => f.Account == state,
            SearchView s => s.Scope == state || s.Scope is null,
            _ => true,
        };
        await ShowAsync(usesAccount ? new UnifiedInboxView() : CurrentView);
    }

    private AccountState AddAccountState(MailAccount account)
    {
        var state = new AccountState(account, provider.OpenMailbox(account), Palette[Accounts.Count % Palette.Length]);
        Accounts.Add(state);
        return state;
    }

    private async Task LoadAllFoldersAsync()
    {
        await Task.WhenAll(Accounts.ToList().Select(LoadFoldersAsync));
        RebuildNav();
    }

    private async Task LoadFoldersAsync(AccountState state)
    {
        try
        {
            state.Folders = await state.Mailbox.GetFoldersAsync();
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    // ---- Navigation -----------------------------------------------------------------------

    public Task ShowUnifiedInboxAsync() => ShowAsync(new UnifiedInboxView());

    /// <summary>0 = all inboxes, 1..n = that account's inbox (for Ctrl+number).</summary>
    public Task ShowByNumberAsync(int number) =>
        number == 0 ? ShowUnifiedInboxAsync()
        : number <= Accounts.Count ? ShowAsync(new FolderView(Accounts[number - 1], Accounts[number - 1].Inbox))
        : Task.CompletedTask;

    public Task ShowNavItemAsync(NavItem item) => item.Kind switch
    {
        NavKind.Unified => ShowUnifiedInboxAsync(),
        NavKind.Account => ShowAsync(new FolderView(item.Account!, item.Account!.Inbox)),
        _ => ShowAsync(new FolderView(item.Account!, item.Folder!)),
    };

    public Task SearchAsync(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return ClearSearchAsync();
        var scope = CurrentView switch
        {
            FolderView f => f.Account,
            SearchView s => s.Scope,
            _ => null,
        };
        return ShowAsync(new SearchView(query, scope));
    }

    public Task ClearSearchAsync() =>
        CurrentView is SearchView ? ShowAsync(_lastBrowseView ?? new UnifiedInboxView()) : Task.CompletedTask;

    public async Task RefreshAsync()
    {
        await Task.WhenAll(ShowAsync(CurrentView), LoadAllFoldersAsync());
    }

    private async Task ShowAsync(MailListView view)
    {
        var ct = Restart(ref _listCts);
        if (view is not SearchView) _lastBrowseView = view;
        CurrentView = view;
        Title = view.Title;
        OnPropertyChanged(nameof(CurrentView));

        // Show what we had straight away, then swap in a fresh first page.
        if (_lists.TryGetValue(view.Key, out var cached))
        {
            ReplaceMessages(cached.Items);
            HasMore = cached.Feed.HasMore;
        }
        else
        {
            ReplaceMessages([]);
            HasMore = false;
        }

        var fresh = new ListState(CreateFeed(view));
        IsLoading = true;
        EmptyText = "";
        try
        {
            var items = await fresh.Feed.NextAsync(PageSize, ct);
            ct.ThrowIfCancellationRequested();
            fresh.Items.AddRange(ToItems(items, view));
            _lists[view.Key] = fresh;
            ReplaceMessages(fresh.Items);
            HasMore = fresh.Feed.HasMore;
            ReportFailures(fresh);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return; // another view took over
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        IsLoading = false;
        UpdateEmptyText();
    }

    public async Task LoadMoreAsync()
    {
        if (IsLoading || _listCts is null || !_lists.TryGetValue(CurrentView.Key, out var state)) return;
        var view = CurrentView;
        var ct = _listCts.Token;
        IsLoading = true;
        try
        {
            var items = ToItems(await state.Feed.NextAsync(PageSize, ct), view);
            ct.ThrowIfCancellationRequested();
            state.Items.AddRange(items);
            foreach (var item in items) Messages.Add(item);
            HasMore = state.Feed.HasMore;
            ReportFailures(state);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        IsLoading = false;
    }

    private MergedMailFeed CreateFeed(MailListView view)
    {
        static (MailAccount, MergedMailFeed.PageFetcher) Source(AccountState a, MergedMailFeed.PageFetcher fetch) =>
            (a.Account, fetch);

        return view switch
        {
            UnifiedInboxView => new(Accounts.Select(a => Source(a,
                (token, ct) => a.Mailbox.GetMessagesAsync(a.Mailbox.InboxFolderId, PageSize, token, ct)))),
            FolderView f => new(new[] { Source(f.Account,
                (token, ct) => f.Account.Mailbox.GetMessagesAsync(f.Folder.Id, PageSize, token, ct)) }),
            SearchView s => new((s.Scope is null ? Accounts.ToArray() : new[] { s.Scope }).Select(a => Source(a,
                (token, ct) => a.Mailbox.SearchAsync(s.Query, PageSize, token, ct)))),
            _ => throw new ArgumentOutOfRangeException(nameof(view)),
        };
    }

    private List<MessageItemViewModel> ToItems(IEnumerable<MailSummary> items, MailListView view)
    {
        var showAccount = view is UnifiedInboxView or SearchView { Scope: null } && Accounts.Count > 1;
        return items
            .Select(i => (Item: i, Account: Accounts.FirstOrDefault(a => a.Account.Id == i.AccountId)))
            .Where(x => x.Account is not null)
            .Select(x => new MessageItemViewModel(x.Item, x.Account!, showAccount))
            .ToList();
    }

    /// <summary>Swaps the list contents but keeps the open message open if it is still there.</summary>
    private void ReplaceMessages(IEnumerable<MessageItemViewModel> items)
    {
        var selectedKey = SelectedMessage?.Key;
        _replacingMessages = true;
        try
        {
            Messages.Clear();
            foreach (var item in items) Messages.Add(item);
            SelectedMessage = selectedKey is null ? null : Messages.FirstOrDefault(m => m.Key == selectedKey);
        }
        finally
        {
            _replacingMessages = false;
        }
        if (SelectedMessage is null && _detailKey is not null) _ = LoadDetailAsync(null);
    }

    private void UpdateEmptyText() => EmptyText = Messages.Count > 0 ? "" : CurrentView switch
    {
        _ when Accounts.Count == 0 => "Add an Outlook account to get started.",
        SearchView => "No messages match your search.",
        _ => "Nothing here.",
    };

    private void RebuildNav()
    {
        var expanded = Nav.SelectMany(Descendants).Where(n => n.IsExpanded).Select(n => n.Key).ToHashSet();
        Nav.Clear();
        Nav.Add(new NavItem(NavKind.Unified, "All inboxes", "\uE715")
        {
            Unread = Accounts.Sum(a => a.Inbox.UnreadCount),
        });
        foreach (var account in Accounts)
        {
            var node = new NavItem(NavKind.Account, account.Account.Address, "\uE77B")
            {
                Account = account,
                Unread = account.Inbox.UnreadCount,
            };
            foreach (var folder in account.Folders) node.Children.Add(FolderNode(account, folder, expanded));
            node.IsExpanded = expanded.Contains(node.Key);
            Nav.Add(node);
        }
    }

    private static NavItem FolderNode(AccountState account, MailFolder folder, HashSet<string> expanded)
    {
        var node = new NavItem(NavKind.Folder, folder.Name, NavItem.GlyphFor(folder.Kind))
        {
            Account = account,
            Folder = folder,
            Unread = folder.Kind is WellKnownFolder.Sent or WellKnownFolder.Drafts or WellKnownFolder.Deleted ? 0 : folder.UnreadCount,
        };
        foreach (var child in folder.Children) node.Children.Add(FolderNode(account, child, expanded));
        node.IsExpanded = expanded.Contains(node.Key);
        return node;
    }

    private static IEnumerable<NavItem> Descendants(NavItem item) => item.Children.SelectMany(Descendants).Prepend(item);

    // ---- The open message -----------------------------------------------------------------

    partial void OnSelectedMessageChanged(MessageItemViewModel? value)
    {
        if (_replacingMessages) return;
        if (value is not null && value.Key == _detailKey) return;
        _ = LoadDetailAsync(value);
    }

    private async Task LoadDetailAsync(MessageItemViewModel? item)
    {
        var ct = Restart(ref _detailCts);
        _detailKey = item?.Key;
        CurrentDetail = null;
        if (item is null)
        {
            IsDetailLoading = false;
            return;
        }

        IsDetailLoading = true;
        try
        {
            var detail = await item.Account.Mailbox.GetMessageAsync(item.Id, ct);
            ct.ThrowIfCancellationRequested();
            CurrentDetail = detail;
            IsDetailLoading = false;
            if (!item.IsRead) await SetReadAsync(item, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            IsDetailLoading = false;
            HandleError(ex);
        }
    }

    // ---- Organising -----------------------------------------------------------------------

    public Task ToggleReadAsync(MessageItemViewModel item) => SetReadAsync(item, !item.IsRead);

    private async Task SetReadAsync(MessageItemViewModel item, bool isRead)
    {
        item.IsRead = isRead;
        try
        {
            await item.Account.Mailbox.SetReadAsync(item.Id, isRead);
        }
        catch (Exception ex)
        {
            item.IsRead = !isRead;
            HandleError(ex);
        }
    }

    public async Task ToggleFlagAsync(MessageItemViewModel item)
    {
        var flagged = !item.IsFlagged;
        item.IsFlagged = flagged;
        try
        {
            await item.Account.Mailbox.SetFlaggedAsync(item.Id, flagged);
        }
        catch (Exception ex)
        {
            item.IsFlagged = !flagged;
            HandleError(ex);
        }
    }

    public async Task DeleteAsync(MessageItemViewModel item)
    {
        try
        {
            await item.Account.Mailbox.DeleteAsync(item.Id);
            RemoveFromLists(item);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    public async Task MoveAsync(MessageItemViewModel item, MailFolder destination)
    {
        try
        {
            await item.Account.Mailbox.MoveAsync(item.Id, destination.Id);
            RemoveFromLists(item);
            // The destination's cached list no longer matches; let it reload when opened.
            _lists.Remove(new FolderView(item.Account, destination).Key);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    /// <summary>Takes a message out of every list and opens the next one.</summary>
    private void RemoveFromLists(MessageItemViewModel item)
    {
        foreach (var list in _lists.Values) list.Items.RemoveAll(m => m.Key == item.Key);
        var index = Messages.IndexOf(item);
        if (index < 0) return;
        Messages.RemoveAt(index);
        SelectedMessage = Messages.Count == 0 ? null : Messages[Math.Min(index, Messages.Count - 1)];
        UpdateEmptyText();
    }

    // ---- Sending (errors go back to the compose dialog so nothing typed is lost) -----------

    public async Task<string?> SendAsync(AccountState from, OutgoingMail mail)
    {
        try
        {
            await from.Mailbox.SendAsync(mail);
            return null;
        }
        catch (Exception ex)
        {
            return DescribeError(ex);
        }
    }

    public async Task<string?> RespondAsync(MessageItemViewModel item, ResponseKind kind, OutgoingMail mail)
    {
        try
        {
            await item.Account.Mailbox.RespondAsync(item.Id, kind, mail);
            return null;
        }
        catch (Exception ex)
        {
            return DescribeError(ex);
        }
    }

    // ---- Errors ---------------------------------------------------------------------------

    private void ReportFailures(ListState state)
    {
        foreach (var (_, error) in state.Feed.Failures.Skip(state.ReportedFailures)) HandleError(error);
        state.ReportedFailures = state.Feed.Failures.Count;
    }

    private void HandleError(Exception ex)
    {
        switch (ex)
        {
            case OperationCanceledException:
                return;
            case SignInRequiredException signIn:
                SignInNeeded = Accounts.FirstOrDefault(a => a.Account.Id == signIn.Account.Id);
                return;
            default:
                ErrorMessage = DescribeError(ex);
                return;
        }
    }

    private static string DescribeError(Exception ex) => ex switch
    {
        SignInRequiredException s => s.Message,
        MailServiceException m => m.Message,
        HttpRequestException => "Couldn't reach Outlook. Check your internet connection and try again.",
        _ => $"Something went wrong: {ex.Message}",
    };

    private static CancellationToken Restart(ref CancellationTokenSource? cts)
    {
        // Not disposed: work started with the old token may still be finishing and registering on it.
        cts?.Cancel();
        cts = new CancellationTokenSource();
        return cts.Token;
    }
}
