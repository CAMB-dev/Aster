using System.ComponentModel;
using Aster.App.ViewModels;
using Aster.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Aster.App.Views;

public sealed partial class MailView : UserControl
{
    /// <summary>WebView2's NavigateToString limit is 2 MB; bigger messages go through a file.</summary>
    private const int MaxInlineHtmlLength = 1_500_000;

    private bool _webViewReady;
    private bool _allowRemoteContent;
    private Uri? _renderFile;
    private string? _renderedKey;
    private MessageItemViewModel? _watchedItem;

    public MailView(MailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        AddKeyboardShortcuts();
        Loaded += async (_, _) => await InitializeWebViewAsync();
    }

    public MailViewModel ViewModel { get; }

    /// <summary>The user wants to change the Outlook app registration.</summary>
    public event EventHandler? SetupRequested;

    // ---- Reading pane ---------------------------------------------------------------------

    private async Task InitializeWebViewAsync()
    {
        try
        {
            await Body.EnsureCoreWebView2Async();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = $"The message viewer (WebView2) couldn't start: {ex.Message}";
            return;
        }
        var core = Body.CoreWebView2;
        core.Settings.IsScriptEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;

        // The reader only ever shows the message. Clicked links open in the user's browser; anything
        // a message tries to open by itself is blocked.
        core.NavigationStarting += (_, e) =>
        {
            var action = ReaderNavigationPolicy.Decide(e.Uri, e.IsUserInitiated, _renderFile);
            if (action == ReaderNavigation.Allow) return;
            e.Cancel = true;
            if (action == ReaderNavigation.OpenExternally) OpenLink(e.Uri);
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (ReaderNavigationPolicy.Decide(e.Uri, e.IsUserInitiated) == ReaderNavigation.OpenExternally)
                OpenLink(e.Uri);
        };

        _webViewReady = true;
        UpdateReadingPane();
    }

    private void OpenLink(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return;
        if (parsed.Scheme == "mailto")
        {
            var to = Uri.UnescapeDataString(parsed.AbsoluteUri["mailto:".Length..].Split('?')[0]);
            _ = ComposeAsync(ComposeMode.New, prefillTo: to);
        }
        else if (parsed.Scheme is "http" or "https")
        {
            _ = Launcher.LaunchUriAsync(parsed);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailViewModel.SelectedMessage) or nameof(MailViewModel.CurrentDetail)
            or nameof(MailViewModel.IsDetailLoading))
            UpdateReadingPane();
    }

    private void UpdateReadingPane()
    {
        var item = ViewModel.SelectedMessage;
        var detail = ViewModel.CurrentDetail;
        WatchItem(item);

        MessageCommands.IsEnabled = item is not null;
        NothingSelected.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        BodyFrame.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        DetailProgress.IsActive = ViewModel.IsDetailLoading;
        UpdateCommandLabels();

        if (item is null || detail is null || detail.Summary.Id != item.Id)
        {
            Header.Visibility = Visibility.Collapsed;
            Body.Visibility = Visibility.Collapsed;
            RemoteContentBar.IsOpen = false;
            _renderedKey = null;
            return;
        }

        Header.Visibility = Visibility.Visible;
        SubjectText.Text = detail.Summary.Subject;
        SenderText.Text = detail.Summary.From?.ToString() ?? "(unknown sender)";
        DateText.Text = detail.Summary.Received.ToLocalTime().ToString("f");
        RecipientsText.Text = "To: " + string.Join(", ", detail.To) +
            (detail.Cc.Count > 0 ? "    Cc: " + string.Join(", ", detail.Cc) : "");
        AccountDot.Fill = Converters.ToBrush(item.AccountColor);
        AccountText.Text = item.AccountAddress;

        if (_renderedKey != item.Key)
        {
            _renderedKey = item.Key;
            _allowRemoteContent = false;
            RenderBody(detail.Body);
        }
    }

    private void RenderBody(MailBody body)
    {
        RemoteContentBar.IsOpen = !_allowRemoteContent && MailHtml.HasRemoteContent(body);
        if (!_webViewReady) return;

        var html = MailHtml.ToDocument(body, _allowRemoteContent);
        Body.Visibility = Visibility.Visible;
        if (html.Length <= MaxInlineHtmlLength)
        {
            Body.NavigateToString(html);
        }
        else
        {
            var file = Path.Combine(AppPaths.Root, "render", "message.html");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, html);
            _renderFile = new Uri(file);
            Body.Source = _renderFile;
        }
    }

    private void ShowRemoteContent_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CurrentDetail is not { } detail) return;
        _allowRemoteContent = true;
        RenderBody(detail.Body);
    }

    private void WatchItem(MessageItemViewModel? item)
    {
        if (_watchedItem == item) return;
        if (_watchedItem is not null) _watchedItem.PropertyChanged -= WatchedItem_PropertyChanged;
        _watchedItem = item;
        if (item is not null) item.PropertyChanged += WatchedItem_PropertyChanged;
    }

    private void WatchedItem_PropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateCommandLabels();

    private void UpdateCommandLabels()
    {
        var item = ViewModel.SelectedMessage;
        ReadButton.Label = item?.IsRead == false ? "Mark read" : "Mark unread";
        FlagButton.Label = item?.IsFlagged == true ? "Unflag" : "Flag";
    }

    // ---- Message commands -----------------------------------------------------------------

    private async void Reply_Click(object sender, RoutedEventArgs e) => await ComposeAsync(ComposeMode.Reply);
    private async void ReplyAll_Click(object sender, RoutedEventArgs e) => await ComposeAsync(ComposeMode.ReplyAll);
    private async void Forward_Click(object sender, RoutedEventArgs e) => await ComposeAsync(ComposeMode.Forward);
    private async void NewMail_Click(object sender, RoutedEventArgs e) => await ComposeAsync(ComposeMode.New);

    private async Task ComposeAsync(ComposeMode mode, string? prefillTo = null)
    {
        if (ViewModel.Accounts.Count == 0)
        {
            ViewModel.ErrorMessage = "Add an account before writing mail.";
            return;
        }

        ComposeDialog dialog;
        if (mode == ComposeMode.New)
        {
            var from = ViewModel.CurrentView switch
            {
                FolderView f => f.Account,
                SearchView { Scope: { } scope } => scope,
                _ => ViewModel.SelectedMessage?.Account,
            };
            dialog = new ComposeDialog(XamlRoot, mode, ViewModel.Accounts, from, null, ViewModel.SendAsync);
            if (prefillTo is not null) dialog.PrefillTo(prefillTo);
        }
        else
        {
            if (ViewModel.SelectedMessage is not { } item) return;
            var kind = mode switch
            {
                ComposeMode.Reply => ResponseKind.Reply,
                ComposeMode.ReplyAll => ResponseKind.ReplyAll,
                _ => ResponseKind.Forward,
            };
            dialog = new ComposeDialog(XamlRoot, mode, ViewModel.Accounts, item.Account, ViewModel.CurrentDetail,
                (_, mail) => ViewModel.RespondAsync(item, kind, mail));
        }
        await ShowDialogAsync(dialog);
    }

    private bool _dialogOpen;

    /// <summary>WinUI allows one ContentDialog at a time and throws on a second; ignore extra requests.</summary>
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen) return ContentDialogResult.None;
        _dialogOpen = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async void ToggleRead_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedMessage is { } item) await ViewModel.ToggleReadAsync(item);
    }

    private async void ToggleFlag_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedMessage is { } item) await ViewModel.ToggleFlagAsync(item);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedMessage is { } item) await ViewModel.DeleteAsync(item);
    }

    private void MoveMenu_Opening(object sender, object e)
    {
        MoveMenu.Items.Clear();
        if (ViewModel.SelectedMessage is not { } item) return;

        var folders = item.Account.FlatFolders().ToList();
        if (folders.Count == 0)
        {
            MoveMenu.Items.Add(new MenuFlyoutItem { Text = "Folders are still loading…", IsEnabled = false });
            return;
        }
        foreach (var (folder, depth) in folders)
        {
            var menuItem = new MenuFlyoutItem
            {
                Text = folder.Name,
                Icon = new FontIcon { Glyph = NavItem.GlyphFor(folder.Kind) },
                Padding = new Thickness(12 + depth * 20, 8, 12, 8),
                IsEnabled = folder.Id != item.Summary.FolderId,
            };
            menuItem.Click += async (_, _) => await ViewModel.MoveAsync(item, folder);
            MoveMenu.Items.Add(menuItem);
        }
    }

    // ---- Navigation, search and accounts --------------------------------------------------

    private async void NavTree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is not NavItem item) return;
        SearchBox.Text = "";
        await ViewModel.ShowNavItemAsync(item);
    }

    private async void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        await ViewModel.SearchAsync(args.QueryText);

    private async void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && sender.Text.Length == 0)
            await ViewModel.ClearSearchAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();
    private async void LoadMore_Click(object sender, RoutedEventArgs e) => await ViewModel.LoadMoreAsync();
    private async void AddAccount_Click(object sender, RoutedEventArgs e) => await ViewModel.AddAccountAsync();
    private void CancelSignIn_Click(object sender, RoutedEventArgs e) => ViewModel.CancelSignIn();
    private void ChangeSetup_Click(object sender, RoutedEventArgs e) => SetupRequested?.Invoke(this, EventArgs.Empty);
    private void ErrorBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.ErrorMessage = null;
    private void SignInBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.SignInNeeded = null;

    private async void SignInAgain_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SignInNeeded is { } account) await ViewModel.ReauthenticateAsync(account);
    }

    private AccountState? _menuAccount;

    /// <summary>The account menu only applies to account nodes; folders get no menu.</summary>
    private void AccountMenu_Opening(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        var node = (menu.Target as FrameworkElement)?.DataContext as NavItem;
        _menuAccount = node is { Kind: NavKind.Account } ? node.Account : null;
        if (_menuAccount is null) menu.Hide();
    }

    private async void AccountReauth_Click(object sender, RoutedEventArgs e)
    {
        if (_menuAccount is { } account) await ViewModel.ReauthenticateAsync(account);
    }

    private async void AccountRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_menuAccount is not { } account) return;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Remove {account.Account.Address} from Aster?",
            Content = "Aster forgets this account's sign-in on this PC. Your mail stays in Outlook, and you can add the account again any time.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await ShowDialogAsync(confirm) == ContentDialogResult.Primary) await ViewModel.SignOutAsync(account);
    }

    // ---- Keyboard -------------------------------------------------------------------------

    private void AddKeyboardShortcuts()
    {
        for (var n = 0; n <= 9; n++)
        {
            var number = n;
            AddShortcut(Root, VirtualKey.Number0 + n, VirtualKeyModifiers.Control, () => ViewModel.ShowByNumberAsync(number));
        }
        AddShortcut(Root, VirtualKey.F5, VirtualKeyModifiers.None, ViewModel.RefreshAsync);
        AddShortcut(Root, VirtualKey.N, VirtualKeyModifiers.Control, () => ComposeAsync(ComposeMode.New));
        AddShortcut(Root, VirtualKey.R, VirtualKeyModifiers.Control, () => ComposeAsync(ComposeMode.Reply));
        AddShortcut(Root, VirtualKey.R, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => ComposeAsync(ComposeMode.ReplyAll));
        AddShortcut(Root, VirtualKey.F, VirtualKeyModifiers.Control, () => ComposeAsync(ComposeMode.Forward));
        AddShortcut(Root, VirtualKey.Q, VirtualKeyModifiers.Control,
            () => ViewModel.SelectedMessage is { } m ? ViewModel.ToggleReadAsync(m) : Task.CompletedTask);
        AddShortcut(Root, VirtualKey.E, VirtualKeyModifiers.Control, () =>
        {
            SearchBox.Focus(FocusState.Keyboard);
            return Task.CompletedTask;
        });
        // Only on the list, so Delete still works while typing in the search box.
        AddShortcut(MessageList, VirtualKey.Delete, VirtualKeyModifiers.None,
            () => ViewModel.SelectedMessage is { } m ? ViewModel.DeleteAsync(m) : Task.CompletedTask);
    }

    private static void AddShortcut(UIElement target, VirtualKey key, VirtualKeyModifiers modifiers, Func<Task> action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += async (_, args) =>
        {
            args.Handled = true;
            await action();
        };
        target.KeyboardAccelerators.Add(accelerator);
    }
}
