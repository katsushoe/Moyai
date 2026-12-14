namespace Moyai.Application.Lifecycle;

/// <summary>開発ライフサイクル操作を表します。</summary>
public enum LifecycleAction
{
    Build,
    BuildClean,
    ReleaseCreate,
    ReleasePublish,
    ReleaseWithdraw,
    /// <summary>Provider上の既存Releaseを既存Tagへ付け直します。</summary>
    ReleaseRetag,
    Deploy,
    DeployRollback,
}
