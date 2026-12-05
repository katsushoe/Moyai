using Moyai.Application.Providers;

namespace Moyai.Application.Authentication;

/// <summary>ClientがScopeを選択できないRepository操作ポリシーです。</summary>
public static class RepositoryAssertionPolicy
{
    public static string Scope(RepositoryOperation operation, string? provider = null) => operation switch
    {
        RepositoryOperation.ProviderVersion or RepositoryOperation.ProviderCapabilities or RepositoryOperation.Status
            or RepositoryOperation.Diff or RepositoryOperation.BranchList or RepositoryOperation.StashList or RepositoryOperation.SettingsGet
            or RepositoryOperation.PullRequestPublishStatus or RepositoryOperation.PullRequestGet or RepositoryOperation.BranchProtectionGet => "repository.read",
        RepositoryOperation.BranchProtectionUpdate or RepositoryOperation.BranchProtectionDelete => provider switch
        {
            "githubie" or "githubbie" => "provider.githubie.branch_protection.write",
            _ => throw new ProviderAuthenticationException("auth_scope_denied"),
        },
        RepositoryOperation.PullRequestMerge => provider switch
        {
            "githubie" or "githubbie" => "provider.githubie.pull_request.merge",
            _ => throw new ProviderAuthenticationException("auth_scope_denied"),
        },
        RepositoryOperation.SettingsUpdate => "repository.settings.write",
        RepositoryOperation.PullRequestPublishCreate or RepositoryOperation.PullRequestCreate => provider switch
        {
            "githubie" or "githubbie" => "provider.githubie.pull_request.write",
            "buckettie" => "provider.buckettie.pr_create",
            _ => throw new ProviderAuthenticationException("auth_scope_denied"),
        },
        RepositoryOperation.StashPush or RepositoryOperation.StashApply or RepositoryOperation.StashDrop => "repository.stash.write",
        RepositoryOperation.Commit or RepositoryOperation.CommitSelected or RepositoryOperation.RepositoryMerge => "repository.commit",
        RepositoryOperation.Push => "repository.push",
        RepositoryOperation.Pull => "repository.pull",
        RepositoryOperation.BranchCreate or RepositoryOperation.BranchDelete or RepositoryOperation.BranchSwitch or RepositoryOperation.BranchCreateLocal => "repository.branch.write",
        RepositoryOperation.TagCreate or RepositoryOperation.TagDelete or RepositoryOperation.TagPush => "repository.tag.write",
        _ => throw new ProviderAuthenticationException("auth_scope_denied"),
    };

    public static IReadOnlyList<string> Scopes(RepositoryOperation operation, string provider) =>
        operation == RepositoryOperation.PullRequestPublishCreate
            ? provider is "githubie" or "githubbie" ? ["repository.push", "provider.githubie.pull_request.write"]
                : throw new ProviderAuthenticationException("auth_scope_denied")
            : [Scope(operation, provider)];

    public static string NormalizeRepository(string repositoryUrl)
    {
        string value = repositoryUrl;
        if (value.StartsWith("git@", StringComparison.Ordinal)) value = "ssh://" + value[4..].Replace(':', '/');
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("https" or "ssh")
            || uri.Query.Length != 0 || uri.Fragment.Length != 0 || (uri.UserInfo.Length != 0 && uri.UserInfo != "git")
            || uri.AbsolutePath.Contains('%', StringComparison.Ordinal))
            throw new ProviderAuthenticationException("auth_project_mismatch");
        string path = uri.AbsolutePath.Trim('/');
        if (path.EndsWith(".git", StringComparison.Ordinal)) path = path[..^4];
        if (path.Length == 0) throw new ProviderAuthenticationException("auth_project_mismatch");
        return uri.IdnHost.ToLowerInvariant() + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "/" + path;
    }
}
