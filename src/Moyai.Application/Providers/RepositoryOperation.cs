namespace Moyai.Application.Providers;

/// <summary>Repository Providerへ委譲する標準操作を表します。</summary>
public enum RepositoryOperation
{
    ProviderVersion,
    ProviderCapabilities,
    Status,
    Diff,
    Commit,
    CommitSelected,
    Push,
    Pull,
    BranchList,
    BranchCreate,
    BranchDelete,
    TagCreate,
    TagDelete,
    TagPush,
    StashPush,
    StashList,
    StashApply,
    StashDrop,
    SettingsGet,
    SettingsUpdate,
    BranchSwitch,
    BranchCreateLocal,
    PullRequestCreate,
    PullRequestGet,
    PullRequestMerge,
    PullRequestPublishCreate,
    PullRequestPublishStatus,
    BranchProtectionGet,
    BranchProtectionUpdate,
    BranchProtectionDelete,
    RepositoryMerge,
}

/// <summary>Repository操作のProvider契約名を提供します。</summary>
public static class RepositoryOperationNames
{
    /// <summary>Repository操作をProvider契約名へ変換します。</summary>
    public static string ContractName(this RepositoryOperation operation) => operation switch
    {
        RepositoryOperation.ProviderVersion => "provider_version",
        RepositoryOperation.ProviderCapabilities => "provider_capabilities",
        RepositoryOperation.Status => "repository_status",
        RepositoryOperation.Diff => "repository_diff",
        RepositoryOperation.Commit => "repository_commit",
        RepositoryOperation.CommitSelected => "repository_commit_selected",
        RepositoryOperation.Push => "push",
        RepositoryOperation.Pull => "pull",
        RepositoryOperation.BranchList => "branch_list",
        RepositoryOperation.BranchCreate => "branch_create",
        RepositoryOperation.BranchDelete => "branch_delete",
        RepositoryOperation.BranchSwitch => "branch_switch",
        RepositoryOperation.BranchCreateLocal => "branch_create_local",
        RepositoryOperation.PullRequestCreate => "pull_request_create",
        RepositoryOperation.PullRequestPublishCreate => "pull_request_publish_create",
        RepositoryOperation.PullRequestPublishStatus => "pull_request_publish_status",
        RepositoryOperation.PullRequestGet => "pull_request_get",
        RepositoryOperation.PullRequestMerge => "pull_request_merge",
        RepositoryOperation.BranchProtectionGet => "branch_protection_get",
        RepositoryOperation.BranchProtectionUpdate => "branch_protection_update",
        RepositoryOperation.BranchProtectionDelete => "branch_protection_delete",
        RepositoryOperation.RepositoryMerge => "repository_merge",
        RepositoryOperation.TagCreate => "tag_create",
        RepositoryOperation.TagDelete => "tag_delete",
        RepositoryOperation.TagPush => "tag_push",
        RepositoryOperation.StashPush => "repository_stash_push",
        RepositoryOperation.StashList => "repository_stash_list",
        RepositoryOperation.StashApply => "repository_stash_apply",
        RepositoryOperation.StashDrop => "repository_stash_drop",
        RepositoryOperation.SettingsGet => "repository_settings_get",
        RepositoryOperation.SettingsUpdate => "repository_settings_update",
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };
}
