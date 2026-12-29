namespace Aster.Core;

public enum ReaderNavigation
{
    /// <summary>Aster's own content loading into the reader.</summary>
    Allow,
    /// <summary>A link the user clicked: open it in their browser (or compose, for mailto).</summary>
    OpenExternally,
    /// <summary>Anything else, such as a page trying to navigate by itself.</summary>
    Block,
}

/// <summary>Decides what the message reader does with a navigation. The reader never leaves the
/// message, and a message can never open anything without the user clicking it.</summary>
public static class ReaderNavigationPolicy
{
    /// <param name="uri">Where the navigation goes.</param>
    /// <param name="isUserInitiated">Whether the user clicked something to start it.</param>
    /// <param name="ownFile">The file Aster renders very large messages from, if any.</param>
    public static ReaderNavigation Decide(string uri, bool isUserInitiated, Uri? ownFile = null)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var target)) return ReaderNavigation.Block;

        if (!isUserInitiated)
        {
            // Aster loads messages with NavigateToString (a data: URI) or, when huge, from its own file.
            // Content can't start navigations itself: scripts are off and meta refresh is stripped.
            var ours = target.Scheme is "data" or "about" || (ownFile is not null && target == ownFile);
            return ours ? ReaderNavigation.Allow : ReaderNavigation.Block;
        }

        return target.Scheme is "http" or "https" or "mailto" ? ReaderNavigation.OpenExternally : ReaderNavigation.Block;
    }
}
