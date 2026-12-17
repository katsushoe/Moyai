using Moyai.Domain.Projects;

namespace Moyai.Application.Providers;

public sealed partial class ProviderRoutingService
{
    /// <summary>
    /// 登録ProjectのRepository Descriptionを、Githubieの所有者経路へ委譲して取得・更新します。
    /// 未対応Providerでは送信せず型付きエラーを返し、結果不明な更新は自動再送しません。
    /// </summary>
    public async Task<RepositoryDescriptionResult> ExecuteRepositoryDescriptionAsync(string projectName, RepositoryOperation operation,
        string? description = null, CancellationToken cancellationToken = default)
    {
        if (operation is not (RepositoryOperation.DescriptionGet or RepositoryOperation.DescriptionUpdate))
            throw new ArgumentOutOfRangeException(nameof(operation));
        bool update = operation == RepositoryOperation.DescriptionUpdate;
        if (update ? !RepositoryDescriptionResult.IsValidDescription(description) : description is not null)
            return RepositoryDescriptionResult.Failure(projectName, null, operation, "repository_description_invalid");
        (Project? project, IRepositoryProvider? provider, string? providerName, string? code) =
            await ResolveOwnerGithubieAsync(projectName, cancellationToken).ConfigureAwait(false);
        if (code is not null) return RepositoryDescriptionResult.Failure(projectName, providerName, operation, code);
        RepositoryProviderResult raw = await provider!.ExecuteAsync(MetadataRequest(project!, operation) with { RepositoryDescription = description },
            cancellationToken).ConfigureAwait(false);
        return RepositoryDescriptionResult.Parse(projectName, "githubie", operation, raw, description);
    }

    /// <summary>
    /// 登録ProjectのRepository Topicsを、Githubieの所有者経路へ委譲して取得・置き換えします。
    /// 置き換えは指定した一覧で全体を置き換え、空配列で全削除します。未対応Providerでは送信しません。
    /// </summary>
    public async Task<RepositoryTopicsResult> ExecuteRepositoryTopicsAsync(string projectName, RepositoryOperation operation,
        IReadOnlyList<string>? topics = null, CancellationToken cancellationToken = default)
    {
        if (operation is not (RepositoryOperation.TopicsGet or RepositoryOperation.TopicsUpdate))
            throw new ArgumentOutOfRangeException(nameof(operation));
        bool update = operation == RepositoryOperation.TopicsUpdate;
        if (update ? !RepositoryTopicsResult.IsValidTopics(topics) : topics is not null)
            return RepositoryTopicsResult.Failure(projectName, null, operation, "repository_topics_invalid");
        (Project? project, IRepositoryProvider? provider, string? providerName, string? code) =
            await ResolveOwnerGithubieAsync(projectName, cancellationToken).ConfigureAwait(false);
        if (code is not null) return RepositoryTopicsResult.Failure(projectName, providerName, operation, code);
        RepositoryProviderResult raw = await provider!.ExecuteAsync(MetadataRequest(project!, operation) with { RepositoryTopics = topics?.ToArray() },
            cancellationToken).ConfigureAwait(false);
        return RepositoryTopicsResult.Parse(projectName, "githubie", operation, raw, topics);
    }

    /// <summary>Repository情報の操作は、Githubieの所有者経路だけへ送ります。送れない理由はコードで返します。</summary>
    private async Task<(Project?, IRepositoryProvider?, string?, string?)> ResolveOwnerGithubieAsync(string projectName, CancellationToken cancellationToken)
    {
        Project? project = await _projects.GetByNameAsync(projectName, cancellationToken).ConfigureAwait(false);
        if (project is null) return (null, null, null, "project_not_found");
        if (string.IsNullOrWhiteSpace(project.RepositoryProvider)) return (project, null, null, "project_repository_not_configured");
        string providerName = ProviderName(project.RepositoryProvider);
        if (providerName is not ("githubie" or "githubbie")) return (project, null, providerName, "provider_capability_missing");
        if (!_providers.TryGetValue(providerName, out IRepositoryProvider? provider)) return (project, null, providerName, "provider_unavailable");
        if (!provider.UsesWindowsOwnerAuthentication) return (project, provider, providerName, "auth_scope_denied");
        return (project, provider, providerName, null);
    }

    private static RepositoryProviderRequest MetadataRequest(Project project, RepositoryOperation operation) =>
        new(project.Name, project.SourcePath ?? "", project.RepositoryUrl ?? "", project.GitRemoteName, operation, null, null,
            ProjectId: project.Id, OperationId: Guid.NewGuid().ToString("N"), ProviderRepositoryId: project.ProviderRepositoryId,
            UseWindowsOwnerAuthentication: true);
}
