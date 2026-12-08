namespace Moyai.Domain.Releases;

/// <summary>削除できないRelease（Draft以外、または削除済み）への削除要求を表します。</summary>
public sealed class ReleaseNotDeletableException : InvalidOperationException
{
    public ReleaseNotDeletableException(ReleaseStatus status, bool alreadyDeleted)
        : base(alreadyDeleted
            ? "Release is already deleted."
            : $"Only a draft release can be deleted; the release is '{status}'. Withdraw a released version instead.")
    {
        Status = status;
        AlreadyDeleted = alreadyDeleted;
    }

    /// <summary>削除要求時のRelease状態です。</summary>
    public ReleaseStatus Status { get; }

    /// <summary>既に削除済みだったかどうかです。</summary>
    public bool AlreadyDeleted { get; }
}
