using Aster.App.ViewModels;
using Aster.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Aster.App.Views;

public enum ComposeMode { New, Reply, ReplyAll, Forward }

/// <summary>Writes a new message, reply or forward. Stays open if sending fails so nothing typed is lost.</summary>
public sealed partial class ComposeDialog : ContentDialog
{
    private readonly ComposeMode _mode;
    private readonly IReadOnlyList<AccountState> _accounts;
    private readonly Func<AccountState, OutgoingMail, Task<string?>> _send;

    public ComposeDialog(
        XamlRoot xamlRoot,
        ComposeMode mode,
        IReadOnlyList<AccountState> accounts,
        AccountState? from,
        MailDetail? original,
        Func<AccountState, OutgoingMail, Task<string?>> send)
    {
        InitializeComponent();
        XamlRoot = xamlRoot;
        _mode = mode;
        _accounts = accounts;
        _send = send;

        FromBox.ItemsSource = accounts.Select(a => a.Account).ToList();
        FromBox.SelectedIndex = from is null ? 0 : Math.Max(0, accounts.ToList().IndexOf(from));
        FromBox.IsEnabled = mode == ComposeMode.New && accounts.Count > 1;

        var subject = original?.Summary.Subject ?? "";
        switch (mode)
        {
            case ComposeMode.New:
                Title = "New message";
                break;
            case ComposeMode.Forward:
                Title = $"Forward: {subject}";
                SubjectBox.Visibility = Visibility.Collapsed;
                break;
            default:
                Title = (mode == ComposeMode.Reply ? "Reply: " : "Reply all: ") + subject;
                SubjectBox.Visibility = Visibility.Collapsed;
                ToBox.Header = "Also send to (optional)";
                ToBox.PlaceholderText = "";
                ReplyToText.Text = "Goes to: " + DescribeReplyRecipients(mode, original, from?.Account.Address);
                ReplyToText.Visibility = Visibility.Visible;
                break;
        }
        Loaded += (_, _) => (mode is ComposeMode.Reply or ComposeMode.ReplyAll ? BodyBox : ToBox).Focus(FocusState.Programmatic);
    }

    private static string DescribeReplyRecipients(ComposeMode mode, MailDetail? original, string? self)
    {
        if (original?.Summary.From is not { } sender) return "the sender";
        var people = new List<MailAddress> { sender };
        if (mode == ComposeMode.ReplyAll) people.AddRange(original.To.Concat(original.Cc));
        return string.Join(", ", people
            .Where(p => !string.Equals(p.Address, self, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(p => p.Address, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.ToString()));
    }

    private async void Send_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!TryBuild(out var from, out var mail, out var problem))
        {
            ShowError(problem);
            args.Cancel = true;
            return;
        }

        var deferral = args.GetDeferral();
        IsPrimaryButtonEnabled = false;
        PrimaryButtonText = "Sending…";
        try
        {
            var error = await _send(from, mail);
            if (error is not null)
            {
                ShowError($"Not sent: {error}");
                args.Cancel = true;
            }
        }
        finally
        {
            IsPrimaryButtonEnabled = true;
            PrimaryButtonText = "Send";
            deferral.Complete();
        }
    }

    private bool TryBuild(out AccountState from, out OutgoingMail mail, out string problem)
    {
        from = null!;
        mail = null!;
        problem = "";
        if (FromBox.SelectedItem is not MailAccount account || _accounts.FirstOrDefault(a => a.Account == account) is not { } state)
        {
            problem = "Choose an account to send from.";
            return false;
        }
        from = state;

        List<MailAddress>? to = null, cc = null, bcc = null;
        string? bad = null;
        if (!AddressList.TryParse(ToBox.Text, out to, out bad) ||
            !AddressList.TryParse(CcBox.Text, out cc, out bad) ||
            !AddressList.TryParse(BccBox.Text, out bcc, out bad))
        {
            problem = $"\"{bad}\" isn't a valid email address.";
            return false;
        }

        if (_mode is ComposeMode.New or ComposeMode.Forward && to.Count + cc.Count + bcc.Count == 0)
        {
            problem = "Add at least one recipient.";
            return false;
        }

        mail = new OutgoingMail(to, cc, bcc, SubjectBox.Text.Trim(), BodyBox.Text);
        return true;
    }

    public void PrefillTo(string addresses) => ToBox.Text = addresses;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
