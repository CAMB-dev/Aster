using Aster.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI;

namespace Aster.App.ViewModels;

public sealed partial class MessageItemViewModel : ObservableObject
{
    public MessageItemViewModel(MailSummary summary, AccountState account, bool showAccount)
    {
        Summary = summary;
        Account = account;
        ShowAccount = showAccount;
        IsRead = summary.IsRead;
        IsFlagged = summary.IsFlagged;
    }

    public MailSummary Summary { get; }
    public AccountState Account { get; }
    public string Id => Summary.Id;

    /// <summary>Unique across accounts.</summary>
    public string Key => $"{Account.Account.Id}|{Id}";

    [ObservableProperty]
    public partial bool IsRead { get; set; }

    [ObservableProperty]
    public partial bool IsFlagged { get; set; }

    public bool ShowAccount { get; }
    public Color AccountColor => Account.Color;
    public string AccountAddress => Account.Account.Address;

    public string FromText => Summary.From switch
    {
        null => "(unknown sender)",
        { Name: { Length: > 0 } name } => name,
        { Address: var address } => address,
    };

    public string Subject => Summary.Subject;
    public string Preview => Summary.Preview.ReplaceLineEndings(" ");
    public string ReceivedText => FormatDate(Summary.Received);
    public bool HasAttachments => Summary.HasAttachments;

    public static string FormatDate(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        var now = DateTimeOffset.Now;
        if (local.Date == now.Date) return local.ToString("t");
        if (local.Date > now.Date.AddDays(-7)) return local.ToString("ddd t");
        return local.Year == now.Year ? local.ToString("M") : local.ToString("d");
    }
}
