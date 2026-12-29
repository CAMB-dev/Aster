using System.Text.Json.Serialization;

namespace Aster.Outlook;

internal sealed record GraphList<T>(
    List<T> Value,
    [property: JsonPropertyName("@odata.nextLink")] string? NextLink);

internal sealed record GraphFolder(
    string Id,
    string? DisplayName,
    int ChildFolderCount,
    int UnreadItemCount,
    int TotalItemCount);

internal sealed record GraphEmailAddress(string? Name, string? Address);

internal sealed record GraphRecipient(GraphEmailAddress? EmailAddress);

internal sealed record GraphFlag(string? FlagStatus);

internal sealed record GraphBody(string? ContentType, string? Content);

internal sealed record GraphMessage(
    string Id,
    string? ParentFolderId,
    string? Subject,
    GraphRecipient? From,
    DateTimeOffset? ReceivedDateTime,
    string? BodyPreview,
    bool IsRead,
    GraphFlag? Flag,
    bool HasAttachments,
    List<GraphRecipient>? ToRecipients,
    List<GraphRecipient>? CcRecipients,
    List<GraphRecipient>? BccRecipients,
    GraphBody? Body);

internal sealed record GraphError(GraphErrorDetail? Error);

internal sealed record GraphErrorDetail(string? Code, string? Message);
