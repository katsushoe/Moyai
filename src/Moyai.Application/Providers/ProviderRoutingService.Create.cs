using System.Text.Json;
using Moyai.Application.Projects;
using Moyai.Domain.Events;
using Moyai.Domain.Projects;

namespace Moyai.Application.Providers;

public sealed partial class ProviderRoutingService
{
    /// <summary>
    /// 登録ProjectのためにProvider上へRepositoryを作成し、成功時だけProjectのURL・Provider・登録ID（と指定時はsourcePath）を記録します。
    /// 既存のリポジトリ設定は上書きせず、結果不明時は自動再送しません。
    /// </summary>
    public async Task<RepositoryProviderResult> ExecuteRepositoryCreateAsync(string projectName, RepositoryCreateInput input,
        string actorType = "client", string actorName = "unspecified", CancellationToken cancellationToken = default)
    {
        const RepositoryOperation operation = RepositoryOperation.RepositoryCreate;
        ArgumentNullException.ThrowIfNull(input);
        try { input.Validate(); }
        catch (ArgumentException exception) { return Failure(operation, "repository_create_invalid", exception.Message); }
        Project? project = await _projects.GetByNameAsync(projectName, cancellationToken).ConfigureAwait(false);
        if (project is null)
            return Failure(operation, "project_not_found", "The Project is not registered. Register it with project_ensure first.");
        if (!string.IsNullOrWhiteSpace(project.RepositoryUrl))
            return Failure(operation, "project_repository_already_configured", "The Project already has a repository URL; repository creation never overwrites it.");
        IRepositoryProvider? provider;
        if (string.IsNullOrWhiteSpace(project.RepositoryProvider))
        {
            // Provider未設定のProjectは、Githubieの所有者経路を使う設定済みProviderを選びます（旧来の静的経路には送りません）。
            provider = _providers.Values.Where(static candidate => candidate.UsesWindowsOwnerAuthentication && candidate.Name is "githubie" or "githubbie")
                .OrderBy(static candidate => candidate.Name == "githubie" ? 0 : 1).FirstOrDefault();
            if (provider is null)
                return Failure(operation, "provider_unavailable", "No Githubie Provider using the owner route is configured. Use runtime_diagnostics to inspect loaded Providers.");
        }
        else
        {
            string providerName = ProviderName(project.RepositoryProvider);
            if (providerName is not ("githubie" or "githubbie"))
                return Failure(operation, "provider_capability_missing", "Repository creation is only agreed for Githubie.");
            if (!_providers.TryGetValue(providerName, out provider))
                return Failure(operation, "provider_unavailable", $"Repository provider '{providerName}' is unavailable. Use runtime_diagnostics to inspect loaded Providers.");
            if (!provider.UsesWindowsOwnerAuthentication)
                return Failure(operation, "auth_scope_denied", "Repository creation requires the Githubie owner route.");
        }

        var request = new RepositoryProviderRequest(project.Name, input.LocalRoot ?? "", "", project.GitRemoteName, operation, null, null,
            DefaultBranch: project.GitDefaultBranch, GitUserName: project.GitUserName, GitUserEmail: project.GitUserEmail, ProjectId: project.Id,
            OperationId: Guid.NewGuid().ToString("N"), ProviderRepositoryId: input.RepositoryId, UseWindowsOwnerAuthentication: true, RepositoryCreate: input);
        RepositoryProviderResult result = await provider.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!result.Ok) return result;

        try
        {
            string before = JsonSerializer.Serialize(project);
            long expectedRevision = project.Revision;
            project.Configure(input.LocalRoot, null, input.RepositoryUrl, provider.Name, null, null, _timeProvider);
            project.SetProviderRepository(input.RepositoryId, _timeProvider);
            await _projects.UpdateAsync(project, expectedRevision, ProjectEvent.Create(project.Id, "project", project.Id, "project_repository_created",
                actorType, actorName, before, JsonSerializer.Serialize(project), null, _timeProvider), cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (Exception exception) when (exception is RevisionConflictException or ArgumentException or InvalidOperationException)
        {
            // Repositoryは作成済みです。再作成せず、Project設定だけを利用者が直す必要があります。
            return result with
            {
                Ok = false,
                ErrorCode = "project_update_failed",
                ErrorMessage = $"The repository was created ({input.RepositoryUrl}) but the Project was not updated: {exception.Message} Do not create it again; set repositoryUrl, repositoryProvider and the Provider repository ID with project_configure and project_provider_repository_set.",
            };
        }
    }
}
