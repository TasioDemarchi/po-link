namespace PoLink.Windows.Network;

/// Coordinates the ordinary H6 exchanges and the file channel on the same
/// Win32 selection sequence. Network file blocks do not hold the round gate.
internal sealed class ClipboardRoundCoordinator
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    private readonly object state = new();
    private LinkCredential? filesReady;
    private LinkCredential? textReady;
    private uint processedTextSequence;
    private uint processedFileSequence;
    private (LinkCredential Link, uint Sequence)? delivered;
    private (LinkCredential Link, uint Sequence, ClipboardItem Item, bool Released)? deferred;

    internal void FilesReady(LinkCredential link, uint sequence)
    {
        lock (state)
        {
            filesReady = link;
            processedFileSequence = sequence;
            delivered = null;
            // A released text/image belongs to the still-live H6 channel. It
            // may be applied there if the original local sequence is unchanged.
            if (deferred is { } pending && (pending.Link != link || pending.Sequence != sequence)) deferred = null;
        }
    }

    internal bool PendingLocalFile(LinkCredential link, uint sequence)
    {
        lock (state) return filesReady == link && processedFileSequence != sequence;
    }

    /// When H6 reaches a new local file before H7, give the file round priority.
    /// Keep a remote H6 update while the file round is unresolved. If the file
    /// wins, discard it; if the file round aborts, H6 can apply it if still current.
    internal bool DeferIncoming(LinkCredential link, uint sequence, ClipboardItem item, bool pendingAtStart)
    {
        lock (state)
        {
            if (pendingAtStart && delivered is { } sent && sent.Link == link && sent.Sequence == sequence)
                return true;
            if (filesReady != link || processedFileSequence == sequence) return false;
            deferred = (link, sequence, item, false);
            return true;
        }
    }

    internal void FileProcessed(LinkCredential link, uint sequence, bool sent)
    {
        lock (state)
        {
            if (filesReady != link) return;
            processedFileSequence = sequence;
            delivered = sent ? (link, sequence) : null;
            if (deferred is { } pending)
            {
                if (pending.Link != link || pending.Sequence != sequence || sent) deferred = null;
                else deferred = (pending.Link, pending.Sequence, pending.Item, true);
            }
        }
    }

    internal void FilesDisconnected(LinkCredential link)
    {
        lock (state)
        {
            if (filesReady != link) return;
            filesReady = null;
            if (deferred is { } pending && pending.Link == link)
                deferred = (pending.Link, pending.Sequence, pending.Item, true);
        }
    }

    internal void TextReady(LinkCredential link, uint sequence)
    {
        lock (state)
        {
            textReady = link;
            processedTextSequence = sequence;
            deferred = null;
        }
    }

    internal void TextProcessed(LinkCredential link, uint sequence)
    {
        lock (state)
        {
            if (textReady == link) processedTextSequence = sequence;
        }
    }

    internal void TextDisconnected(LinkCredential link)
    {
        lock (state)
        {
            if (textReady == link) textReady = null;
        }
    }

    /// An ordinary Windows copy must get its H6 round before H7 can ask Linux
    /// for files. This also covers a file poll winning the semaphore first.
    internal bool DeferFilePoll(LinkCredential link, FileClipboardSelection current, uint previousFileSequence)
    {
        if (current.Kind != FileSelectionKind.Other) return false;
        lock (state)
            return textReady == link ? processedTextSequence != current.Sequence : previousFileSequence != current.Sequence;
    }

    internal ClipboardItem? TakeReleased(LinkCredential link, uint sequence)
    {
        lock (state)
        {
            if (deferred is not { Released: true } pending) return null;
            deferred = null;
            return pending.Link == link && pending.Sequence == sequence ? pending.Item : null;
        }
    }
}
