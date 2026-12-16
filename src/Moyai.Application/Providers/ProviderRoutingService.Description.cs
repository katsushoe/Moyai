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
        var project = await _projects.GetByNameAsync(projectName, cancellationToken).ConfigureAwait(false);
        if (project is null) return RepositoryDescriptionResult.Failure(projectName, null, operation, "project_not_found");
        if (string.IsNullOrWhiteSpace(project.RepositoryProvider))
            return RepositoryDescriptionResult.Failure(projectName, null, operation, "project_repository_not_configured");
        string providerName = ProviderName(project.RepositoryProvider);
        if (providerName is not ("githubie" or "githubbie"))
            return RepositoryDescriptionResult.Failure(projectName, providerName, operation, "provider_capability_missing");
        if (!_providers.TryGetValue(providerName, out IRepositoryProvider? provider))
            return RepositoryDescriptionResult.Failure(projectName, providerName, operation, "provider_unavailable");
        if (!provider.UsesWindowsOwnerAuthentication)
            return RepositoryDescriptionResult.Failure(projectName, providerName, operation, "auth_scope_denied");

        var request = new RepositoryProviderRequest(project.Name, project.SourcePath ?? "", project.RepositoryUrl ?? "", project.GitRemoteName,
            operation, null, null, ProjectId: project.Id, OperationId: Guid.NewGuid().ToString("N"), ProviderRepositoryId: project.ProviderRepositoryId,
            UseWindowsOwnerAuthentication: true, RepositoryDescription: description);
        RepositoryProviderResult raw = await provider.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        return RepositoryDescriptionResult.Parse(projectName, "githubie", operation, raw, description);
    }
}
