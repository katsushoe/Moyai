using Microsoft.Data.Sqlite;
using Moyai.Application.Authentication;
using Moyai.Application.Projects;
using Moyai.Application.Providers;
using Moyai.Domain.Authentication;
using Moyai.Infrastructure.Persistence;

namespace Moyai.Infrastructure.Tests.Persistence;

public sealed class ProviderRoutingServiceTests
{
    [Fact]
    public async Task ExecuteAsyncRoutesMutationWithAudienceToken()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);

        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.Push);

        Assert.True(result.Ok);
        Assert.Equal("githubbie", provider.Name);
        Assert.NotNull(provider.LastRequest?.ServiceToken);
        Assert.Equal(RepositoryOperation.Push, provider.LastRequest?.Operation);
    }

    [Fact]
    public async Task ExecuteAsyncAllowsReadWithoutServiceToken()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false);

        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.Status);

        Assert.True(result.Ok);
        Assert.Null(provider.LastRequest?.ServiceToken);
    }

    [Fact]
    public async Task ExecuteAsyncFailsClosedWhenMutationTokenIsMissing()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false);

        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.Commit, "message");

        Assert.False(result.Ok);
        Assert.Equal("invalid_service_token", result.ErrorCode);
        Assert.Equal("repository_commit", result.Operation);
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task ExecuteAsyncFailsClosedWhenWriteScopeIsMissing()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true, scope: "repository.read");

        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.Pull);

        Assert.False(result.Ok);
        Assert.Equal("service_token_scope_missing", result.ErrorCode);
        Assert.Equal("pull", result.Operation);
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task ExecuteAsyncRoutesBranchMutationWithRepositoryContext()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);

        await service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreate, branch: "feature/test", source: "main");

        RepositoryProviderRequest request = Assert.IsType<RepositoryProviderRequest>(provider.LastRequest);
        Assert.Equal("feature/test", request.Branch);
        Assert.Equal("main", request.BranchSource);
        Assert.Equal("source", request.SourcePath);
        Assert.Equal("https://github.com/example/moyai", request.RepositoryUrl);
        Assert.Null(request.RemoteName);
        Assert.NotNull(request.ServiceToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("HEAD~1")]
    [InlineData("main^2")]
    [InlineData("refs/heads/main..develop")]
    public async Task ExecuteAsyncRejectsInvalidBranchSource(string? source)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);

        ArgumentException exception = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreate, branch: "feature/test", source: source));

        Assert.Equal("source", exception.ParamName);
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task ExecuteAsyncRoutesFullCommitShaBranchSource()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);
        const string source = "0123456789abcdef0123456789abcdef01234567";

        await service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreate, branch: "feature/test", source: source);

        Assert.Equal(source, provider.LastRequest?.BranchSource);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task ExecuteAsyncRejectsTagCreateWithoutSource(string? source)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => service.ExecuteAsync("Moyai", RepositoryOperation.TagCreate, tag: "v1.0.0", source: source));

        Assert.Null(provider.LastRequest);
    }

    [Theory]
    [InlineData("develop")]
    [InlineData("0123456789abcdef0123456789abcdef01234567")]
    public async Task ExecuteAsyncRoutesTagCreateSource(string source)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);

        await service.ExecuteAsync("Moyai", RepositoryOperation.TagCreate, tag: "v1.0.0", source: source);

        Assert.Equal(source, provider.LastRequest?.BranchSource);
    }

    [Fact]
    public async Task BranchSwitchUsesProjectIdentityAndMappedRepositoryWithoutMutation()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false, mapped: true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchSwitch, branch: "feature/existing");
        Assert.True(result.Ok);
        RepositoryProviderRequest request = Assert.IsType<RepositoryProviderRequest>(provider.LastRequest);
        Assert.True(request.UseAssertion);
        Assert.NotEqual(Guid.Empty, request.ProjectId);
        Assert.Equal("registered", request.RepositoryId);
        Assert.Equal("feature/existing", request.Branch);
        Assert.Null(request.BranchSource);
        Assert.Null(request.ServiceToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task BranchSwitchRejectsMissingBranchBeforeDispatch(string? branch)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => service.ExecuteAsync("Moyai", RepositoryOperation.BranchSwitch, branch: branch));
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task BranchSwitchRejectsLegacyEvenWithGenericWriteToken()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchSwitch, branch: "develop");
        Assert.Equal("auth_scope_denied", result.ErrorCode);
        Assert.Null(provider.LastRequest);
    }

    [Fact]
    public async Task UnknownBranchSwitchOutcomeDoesNotRetryExpiryCode()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false);
        provider.Next = new(false, "branch_switch", null, "auth_assertion_expired", null, true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchSwitch, branch: "develop");
        Assert.True(result.ResultUnknown);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("develop")]
    [InlineData("v1.0.1.0")]
    [InlineData("0123456789abcdef0123456789abcdef01234567")]
    public async Task LocalBranchCreationForwardsExplicitSourceAndProjectIdentity(string source)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false, mapped: true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreateLocal, branch: "feature/local", source: source);
        Assert.True(result.Ok);
        RepositoryProviderRequest request = Assert.IsType<RepositoryProviderRequest>(provider.LastRequest);
        Assert.Equal(RepositoryOperation.BranchCreateLocal, request.Operation);
        Assert.Equal("feature/local", request.Branch);
        Assert.Equal(source, request.BranchSource);
        Assert.Equal("registered", request.RepositoryId);
        Assert.NotEqual(Guid.Empty, request.ProjectId);
        Assert.Equal("https://github.com/example/moyai", request.RepositoryUrl);
        Assert.True(request.UseAssertion);
        Assert.Null(request.ServiceToken);
    }

    [Theory]
    [InlineData(null, "main", "branch")]
    [InlineData("", "main", "branch")]
    [InlineData("feature/local", null, "source")]
    [InlineData("feature/local", " ", "source")]
    [InlineData("feature/local", "HEAD", "source")]
    [InlineData("feature/local", "HEAD~1", "source")]
    [InlineData("feature/local", "main^2", "source")]
    [InlineData("feature/local", "refs/remotes/origin/main", "source")]
    [InlineData("feature/local", "-main", "source")]
    [InlineData("feature/local", "part.lock/next", "source")]
    [InlineData("feature/local", "main//next", "source")]
    [InlineData("feature/local", "main/.hidden", "source")]
    [InlineData("bad..branch", "main", "branch")]
    [InlineData("HEAD", "main", "branch")]
    public async Task LocalBranchCreationRejectsInvalidInputsBeforeDispatch(string? branch, string? source, string parameterName)
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false);
        ArgumentException exception = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreateLocal, branch: branch, source: source));
        // MCPのエラー文に出る引数名が、実際に誤っている引数を指すことを確認します。
        Assert.Equal(parameterName, exception.ParamName);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task LocalBranchCreationRejectsLegacyWriteToken()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreateLocal, branch: "feature/local", source: "main");
        Assert.Equal("auth_scope_denied", result.ErrorCode);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task LocalBranchCreationUnknownExpiryIsNotRetried()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false);
        provider.Next = new(false, "branch_create_local", null, "auth_assertion_expired", null, true);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.BranchCreateLocal, branch: "feature/local", source: "main");
        Assert.True(result.ResultUnknown);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task PullRequestUsesMappedProjectContextAndDoesNotRetryUnknownResult()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false, mapped: true);
        provider.Next = new(false, "pull_request_create", null, "auth_assertion_expired", null, true);
        var result = await service.ExecutePullRequestAsync("Moyai", new("docs/proposal", "main", "Title", "", false));
        Assert.Equal("unknown", result.Error!.Outcome);
        Assert.Equal(1, provider.Calls);
        Assert.Equal("registered", provider.LastRequest!.RepositoryId);
        Assert.NotEqual(Guid.Empty, provider.LastRequest.ProjectId);
        Assert.True(provider.LastRequest.UseAssertion);
        Assert.Equal("docs/proposal", provider.LastRequest.PullRequest!.SourceBranch);
        Assert.Null(provider.LastRequest.ServiceToken);
    }

    [Fact]
    public async Task PullRequestRejectsUnknownProjectAndLegacyBeforeDispatch()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);
        var input = new PullRequestInput("docs/proposal", "main", "Title", "", false);
        var missing = await service.ExecutePullRequestAsync("Unknown", input);
        Assert.Equal("project_not_found", missing.Error!.Code);
        var legacy = await service.ExecutePullRequestAsync("Moyai", input);
        Assert.Equal("auth_scope_denied", legacy.Error!.Code);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task OwnerRouteSkipsLegacyTokenAndDoesNotRetryAssertionExpiry()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, mapped: true);
        provider.UsesWindowsOwnerAuthentication = true;
        provider.Next = new(false, "commit", null, "auth_assertion_expired", null);
        RepositoryProviderResult result = await service.ExecuteAsync("Moyai", RepositoryOperation.Commit, message: "Owner fixture");
        Assert.Equal("auth_assertion_expired", result.ErrorCode);
        Assert.Equal(1, provider.Calls);
        Assert.True(provider.LastRequest!.UseWindowsOwnerAuthentication);
        Assert.False(provider.LastRequest.UseAssertion);
        Assert.Null(provider.LastRequest.ServiceToken);
        Assert.Equal("registered", provider.LastRequest.RepositoryId);
        Assert.NotEqual(Guid.Empty, provider.LastRequest.ProjectId);
    }

    [Fact]
    public async Task MergeUsesMappedContextAndNeverRetriesEvenKnownAssertionExpiry()
    {
        await using var fixture = new RoutingFixture();
        var (service, provider) = await fixture.CreateAsync(issueToken: false, legacy: false, mapped: true);
        provider.Next = new(false, "pull_request_merge", null, "auth_assertion_expired", null);
        var result = await service.ExecutePullRequestStateAsync("Moyai", new(42), new(42, "merge", new string('a', 40)));
        Assert.False(result.Ok);
        Assert.False(result.Error!.Retryable);
        Assert.Equal("not_executed", result.Error.Outcome);
        Assert.Equal(1, provider.Calls);
        Assert.Equal("registered", provider.LastRequest!.RepositoryId);
        Assert.True(provider.LastRequest.UseAssertion);
        Assert.Null(provider.LastRequest.ServiceToken);
        Assert.NotEqual(Guid.Empty, provider.LastRequest.ProjectId);
        Assert.Equal(42, provider.LastRequest.PullRequestMerge!.PullRequestId);
    }

    [Fact]
    public async Task MergeRejectsInvalidInputMissingProjectAndLegacyWithoutDispatch()
    {
        await using var fixture = new RoutingFixture();
        var (service, provider) = await fixture.CreateAsync(issueToken: true);
        var input = new PullRequestMergeInput(42, "merge", new string('a', 40));
        var invalid = await service.ExecutePullRequestStateAsync("Moyai", new(43), input);
        Assert.Equal("pull_request_invalid", invalid.Error!.Code);
        var missing = await service.ExecutePullRequestStateAsync("Unknown", new(42), input);
        Assert.Equal("project_not_found", missing.Error!.Code);
        var legacy = await service.ExecutePullRequestStateAsync("Moyai", new(42), input);
        Assert.Equal("auth_scope_denied", legacy.Error!.Code);
        Assert.Equal(0, provider.Calls);
    }

    private static readonly RepositoryMergeInput MergeInput = new("develop", new string('a', 40), "branch", "main", new string('b', 40), "allow");

    [Fact]
    public async Task MergeUsesMappedProjectAndDoesNotRetryUnknownResult()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: false, legacy: false, mapped: true);
        provider.Next = new(false, "repository_merge", null, "auth_assertion_expired", null, true);
        RepositoryProviderResult result = await service.ExecuteMergeAsync("Moyai", MergeInput);
        Assert.True(result.ResultUnknown);
        Assert.Equal(1, provider.Calls);
        Assert.Equal("registered", provider.LastRequest!.RepositoryId);
        Assert.Same(MergeInput, provider.LastRequest.RepositoryMerge);
    }

    [Fact]
    public async Task MergeRejectsUnregisteredProjectInvalidInputAndLegacyBeforeDispatch()
    {
        await using var fixture = new RoutingFixture();
        (ProviderRoutingService service, RecordingProvider provider) = await fixture.CreateAsync(issueToken: true);
        Assert.Equal("project_not_found", (await service.ExecuteMergeAsync("Unknown", MergeInput)).ErrorCode);
        Assert.Equal("merge_request_invalid", (await service.ExecuteMergeAsync("Moyai", MergeInput with { ExpectedHead = "HEAD" })).ErrorCode);
        Assert.Equal("auth_scope_denied", (await service.ExecuteMergeAsync("Moyai", MergeInput)).ErrorCode);
        Assert.Equal(0, provider.Calls);
    }

    private sealed class RoutingFixture : IAsyncDisposable
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"moyai-routing-{Guid.NewGuid():N}.db");

        public async Task<(ProviderRoutingService Service, RecordingProvider Provider)> CreateAsync(bool issueToken, string scope = "repository.write", bool legacy = true, bool mapped = false)
        {
            string connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString();
            var options = new SqliteDatabaseOptions(connectionString);
            await new SqliteDatabaseInitializer(options).InitializeAsync(CancellationToken.None);
            var projectRepository = new SqliteProjectRepository(options);
            var projectService = new ProjectService(projectRepository, TimeProvider.System);
            await projectService.CreateAsync(new CreateProjectCommand("Moyai", "source", "install", "https://github.com/example/moyai", null, "dotnet", "local", "test", "routing"));
            if (mapped) await projectService.SetProviderRepositoryAsync("Moyai", 1, "registered", false, "test", "routing");
            var tokenRepository = new SqliteServiceTokenRepository(options);
            if (issueToken)
            {
                ServiceToken token = ServiceToken.Issue("githubbie", [scope], DateTimeOffset.UtcNow.AddMinutes(10), TimeProvider.System);
                await tokenRepository.AddAsync(token);
            }
            var provider = new RecordingProvider();
            return (new ProviderRoutingService(projectRepository, tokenRepository, [provider], TimeProvider.System,
                legacy ? new RepositoryAuthentication("legacy", DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1)) : null), provider);
        }

        public ValueTask DisposeAsync()
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingProvider : IRepositoryProvider
    {
        public string Name => "githubbie";
        public bool UsesWindowsOwnerAuthentication { get; set; }
        public RepositoryProviderRequest? LastRequest { get; private set; }
        public RepositoryProviderResult? Next { get; set; }
        public int Calls { get; private set; }

        public Task<RepositoryProviderResult> ExecuteAsync(RepositoryProviderRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            Calls++;
            return Task.FromResult(Next ?? new RepositoryProviderResult(true, request.Operation.ToString(), "ok", null, null));
        }
    }
}
