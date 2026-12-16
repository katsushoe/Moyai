using Microsoft.Data.Sqlite;
using Moyai.Application.Authentication;
using Moyai.Application.Projects;
using Moyai.Application.Providers;
using Moyai.Infrastructure.Persistence;

namespace Moyai.Infrastructure.Tests.Persistence;

public sealed class RepositoryDescriptionRoutingTests : IAsyncDisposable
{
    private const string Success = """{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","default_branch":"main","description":"New text"}}""";
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"moyai-description-{Guid.NewGuid():N}.db");
    private SqliteProjectRepository _projects = null!;

    [Fact]
    public async Task UpdateIsRoutedThroughTheOwnerRouteWithTheProviderRepositoryId()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        provider.Next = new(true, "repository_description_update", Success, null, null);
        RepositoryDescriptionResult result = await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionUpdate, "New text");
        Assert.True(result.Ok);
        Assert.Equal("repository_description_update", result.Operation);
        Assert.Equal("githubie", result.Provider);
        Assert.Equal("New text", result.Repository!.Description);
        RepositoryProviderRequest request = provider.LastRequest!;
        Assert.Equal(RepositoryOperation.DescriptionUpdate, request.Operation);
        Assert.Equal("cupper", request.RepositoryId);
        Assert.Equal("New text", request.RepositoryDescription);
        Assert.True(request.UseWindowsOwnerAuthentication);
        Assert.False(request.UseAssertion);
        Assert.Null(request.ServiceToken);
    }

    [Fact]
    public async Task UnsupportedProviderReturnsTypedErrorWithoutDispatch()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        RepositoryDescriptionResult result = await routing.ExecuteRepositoryDescriptionAsync("Bucket", RepositoryOperation.DescriptionGet);
        Assert.False(result.Ok);
        Assert.Equal("buckettie", result.Provider);
        Assert.Equal(new RepositoryDescriptionError("provider_capability_missing", "not_executed", false, "use_supported_provider"), result.Error);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UnsafeRequestsAreRejectedBeforeDispatch()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        Assert.Equal("project_not_found", (await routing.ExecuteRepositoryDescriptionAsync("Unknown", RepositoryOperation.DescriptionGet)).Error!.Code);
        Assert.Equal("project_repository_not_configured", (await routing.ExecuteRepositoryDescriptionAsync("Bare", RepositoryOperation.DescriptionGet)).Error!.Code);
        Assert.Equal("repository_description_invalid", (await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionUpdate, new string('d', 351))).Error!.Code);
        Assert.Equal("repository_description_invalid", (await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionUpdate)).Error!.Code);
        Assert.Equal("repository_description_invalid", (await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionGet, "x")).Error!.Code);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.Status));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task NonOwnerGithubieRouteIsRejected()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: false);
        Assert.Equal("auth_scope_denied", (await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionGet)).Error!.Code);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UnknownProviderOutcomeIsReportedWithoutRetry()
    {
        (ProviderRoutingService routing, Provider provider) = await CreateAsync(owner: true);
        provider.Next = new(false, "repository_description_update", null, "provider_result_unknown", null, true);
        RepositoryDescriptionResult result = await routing.ExecuteRepositoryDescriptionAsync("Cupper", RepositoryOperation.DescriptionUpdate, "New text");
        Assert.Equal(new RepositoryDescriptionError("provider_result_unknown", "unknown", false, "check_status"), result.Error);
        Assert.Equal(1, provider.Calls);
    }

    private async Task<(ProviderRoutingService, Provider)> CreateAsync(bool owner)
    {
        string connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString();
        var options = new SqliteDatabaseOptions(connectionString);
        await new SqliteDatabaseInitializer(options).InitializeAsync(CancellationToken.None);
        _projects = new SqliteProjectRepository(options);
        var service = new ProjectService(_projects, TimeProvider.System);
        await service.CreateAsync(new CreateProjectCommand("Cupper", "source", null, "https://github.com/katsushoe/Cupper.git", "githubbie", "", "", "test", "create"));
        var cupper = await _projects.GetRequiredAsync("Cupper");
        cupper.SetProviderRepository("cupper", TimeProvider.System);
        await _projects.UpdateAsync(cupper, 1, Moyai.Domain.Events.ProjectEvent.Create(cupper.Id, "project", cupper.Id, "project_updated", "test", "map",
            null, null, null, TimeProvider.System), CancellationToken.None);
        await service.CreateAsync(new CreateProjectCommand("Bucket", "source", null, "https://bitbucket.org/example/bucket.git", "buckettie", "", "", "test", "create"));
        await service.CreateAsync(new CreateProjectCommand("Bare", "", null, "", null, "", "", "test", "create"));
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
            return Task.FromResult(Next ?? new RepositoryProviderResult(true, "repository_description_get", Success, null, null));
        }
    }
}
