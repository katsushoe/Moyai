namespace Moyai.Application.Providers;

public sealed partial class ProviderRoutingService
{
    /// <summary>登録Projectの現在branchへの取り込みをProviderへ委譲します。衝突解消の推測や自動再送は行いません。</summary>
    public async Task<RepositoryProviderResult> ExecuteMergeAsync(string projectName, RepositoryMergeInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        try { input.Validate(); }
        catch (ArgumentException exception) { return Failure(RepositoryOperation.RepositoryMerge, "merge_request_invalid", exception.Message); }
        if (await _projects.GetByNameAsync(projectName, cancellationToken).ConfigureAwait(false) is null)
            return Failure(RepositoryOperation.RepositoryMerge, "project_not_found", "The Project is not registered. Select a registered name from list_projects.");
        return await ExecuteAsync(projectName, RepositoryOperation.RepositoryMerge, repositoryMerge: input, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
