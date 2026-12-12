using Microsoft.Data.Sqlite;
using Moyai.Application.Authentication;
using Moyai.Application.Projects;
using Moyai.Application.Providers;
using Moyai.Domain.Projects;
using Moyai.Infrastructure.Persistence;

namespace Moyai.Infrastructure.Tests.Persistence;

public sealed class RepositoryCreateRoutingTests : IAsyncDisposable
{
    private static readonly RepositoryCreateInput Input = new("freshrepo", "katsushoe", "FreshRepo", LocalRoot: @"F:\Workspace\Projects\FreshRepo");
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"moyai-create-{Guid.NewGuid():N}.db");
    private SqliteProjectRepository _projects = null!;
    private ProjectService _service = null!;

    [Fact]
    public async Task SuccessRecordsRepositoryOnTheProjectInOneRevision()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        RepositoryProviderResult result = await routing.ExecuteRepositoryCreateAsync("Fresh", Input, "test", "create");
        Assert.True(result.Ok, result.ErrorMessage);
        Assert.Equal(1, provider.Calls);
        RepositoryProviderRequest request = provider.LastRequest!;
        Assert.Equal(RepositoryOperation.RepositoryCreate, request.Operation);
        Assert.Equal("freshrepo", request.RepositoryId);
        Assert.True(request.UseWindowsOwnerAuthentication);
        Assert.False(request.UseAssertion);
        Assert.Null(request.ServiceToken);
        Project project = await _projects.GetRequiredAsync("Fresh");
        Assert.Equal("https://github.com/katsushoe/FreshRepo.git", project.RepositoryUrl);
        // 実際に使った所有者経路のProvider名を記録し、以後の操作も同じ経路へ送ります。
        Assert.Equal("githubbie", project.RepositoryProvider);
        Assert.Equal("freshrepo", project.ProviderRepositoryId);
        Assert.Equal(@"F:\Workspace\Projects\FreshRepo", project.SourcePath);
    }

    [Fact]
    public async Task FailureOrUnknownResultLeavesTheProjectUnchanged()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        provider.Next = new(false, "repository_create", null, "repository_already_exists", null);
        Assert.Equal("repository_already_exists", (await routing.ExecuteRepositoryCreateAsync("Fresh", Input)).ErrorCode);
        provider.Next = new(false, "repository_create", null, "provider_result_unknown", null, true);
        Assert.True((await routing.ExecuteRepositoryCreateAsync("Fresh", Input)).ResultUnknown);
        Project project = await _projects.GetRequiredAsync("Fresh");
        Assert.True(string.IsNullOrEmpty(project.RepositoryUrl));
        Assert.Null(project.ProviderRepositoryId);
        Assert.Equal(1, project.Revision);
    }

    [Fact]
    public async Task UnsafeRequestsAreRejectedBeforeDispatch()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        Assert.Equal("project_not_found", (await routing.ExecuteRepositoryCreateAsync("Unknown", Input)).ErrorCode);
        Assert.Equal("repository_create_invalid", (await routing.ExecuteRepositoryCreateAsync("Fresh", Input with { Visibility = "internal" })).ErrorCode);
        Assert.Equal("project_repository_already_configured", (await routing.ExecuteRepositoryCreateAsync("Existing", Input)).ErrorCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal("https://github.com/example/existing", (await _projects.GetRequiredAsync("Existing")).RepositoryUrl);
    }

    [Fact]
    public async Task NonOwnerRouteIsRejectedBeforeDispatch()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: false);
        // Provider未設定のProjectでは、所有者経路のGithubieがなければ送信しません。
        Assert.Equal("provider_unavailable", (await routing.ExecuteRepositoryCreateAsync("Fresh", Input)).ErrorCode);
        await _service.CreateAsync(new CreateProjectCommand("Static", "", null, "", "githubbie", "", "", "test", "create"));
        // Providerを明示した静的経路のProjectは、認可範囲外として拒否します。
        Assert.Equal("auth_scope_denied", (await routing.ExecuteRepositoryCreateAsync("Static", Input)).ErrorCode);
        Assert.Equal(0, provider.Calls);
    }

    private async Task<(ProviderRoutingService, Provider)> CreateAsync(bool owner)
    {
        string connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString();
        var options = new SqliteDatabaseOptions(connectionString);
        await new SqliteDatabaseInitializer(options).InitializeAsync(CancellationToken.None);
        _projects = new SqliteProjectRepository(options);
        _service = new ProjectService(_projects, TimeProvider.System);
        await _service.CreateAsync(new CreateProjectCommand("Fresh", "", null, "", null, "", "", "test", "create"));
        await _service.CreateAsync(new CreateProjectCommand("Existing", "source", null, "https://github.com/example/existing", null, "", "", "test", "create"));
        var provider = new Provider { UsesWindowsOwnerAuthentication = owner };
        return (new ProviderRoutingService(_projects, new SqliteServiceTokenRepository(options), [provider], TimeProvider.System,
            new RepositoryAuthentication("legacy", DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1))), provider);
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath)) File.Delete(_databasePath);
        return ValueTask.CompletedTask;
    }

    private sealed class Provider : IRepositoryProvider
    {
        public string Name => "githubbie";
        public bool UsesWindowsOwnerAuthentication { get; init; }
        public RepositoryProviderRequest? LastRequest { get; private set; }
        public RepositoryProviderResult? Next { get; set; }
        public int Calls { get; private set; }

        public Task<RepositoryProviderResult> ExecuteAsync(RepositoryProviderRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            Calls++;
            return Task.FromResult(Next ?? new RepositoryProviderResult(true, "repository_create", "{\"ok\":true}", null, null));
        }
    }
}
