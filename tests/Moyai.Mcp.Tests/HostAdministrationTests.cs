using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using Moyai.Application.Authentication;
using Moyai.Configuration;
using Moyai.Domain.Authentication;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

/// <summary>鍵・Token管理がMCPに出ず、制御パイプ経由でだけ実行されることを確認します（ADR 0028）。</summary>
public sealed class HostAdministrationTests
{
    private static readonly string[] RemovedTools =
    [
        "token_issue", "token_rotate", "token_revoke",
        "assertion_key_prepare", "assertion_key_activate", "assertion_key_revoke",
        "assertion_protector_rotate", "assertion_secret_rewrap",
    ];

    [Fact]
    public void KeyAndTokenMutationsAreNotMcpTools()
    {
        string[] names = typeof(MoyaiTools).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToArray();
        Assert.Contains("assertion_key_get", names);
        Assert.Contains("token_cleanup", names);
        foreach (string removed in RemovedTools) Assert.DoesNotContain(removed, names);
    }

    [Fact]
    public async Task ActivateRequiresKidAndPassesConfirmationAndOverlap()
    {
        var assertions = new FakeAssertions();
        var administration = new HostAdministration(assertions, Tokens());
        await administration.ExecuteAsync("assertion-key-activate",
            new Dictionary<string, string?> { ["kid"] = "k1", ["trust-distribution-confirmed"] = "true", ["overlap-seconds"] = "600" }, CancellationToken.None);
        Assert.Equal(("k1", 600, true), assertions.Activated);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            administration.ExecuteAsync("assertion-key-activate", new Dictionary<string, string?>(), CancellationToken.None));
    }

    [Fact]
    public async Task UnknownOptionsAndCommandsAreRejectedBeforeExecution()
    {
        var assertions = new FakeAssertions();
        var administration = new HostAdministration(assertions, Tokens());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            administration.ExecuteAsync("assertion-key-revoke", new Dictionary<string, string?> { ["kid"] = "k1", ["force"] = "true" }, CancellationToken.None));
        Assert.Null(assertions.Revoked);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            administration.ExecuteAsync("assertion-key-get", new Dictionary<string, string?>(), CancellationToken.None));
    }

    [Fact]
    public async Task TokenIssueSplitsScopesAndReturnsTheSecretOnce()
    {
        var repository = new FakeTokens();
        var administration = new HostAdministration(new FakeAssertions(), new ServiceTokenLifecycleService(repository, TimeProvider.System));
        object result = await administration.ExecuteAsync("token-issue", new Dictionary<string, string?>
        {
            ["audience"] = "testprovider",
            ["scopes"] = "read, write",
            ["actor-type"] = "user",
            ["actor-name"] = "tester",
        }, CancellationToken.None);
        ServiceToken token = Assert.IsType<ServiceToken>(result);
        Assert.Equal("testprovider", token.Audience);
        Assert.Equal(["read", "write"], token.Scopes.Order(StringComparer.Ordinal));
        Assert.Single(repository.Issued);
    }

    [Fact]
    public async Task ControlPipeRunsAdministrationAndReportsTypedErrors()
    {
        string pipeName = "moyai-admin-" + Guid.NewGuid().ToString("N");
        var assertions = new FakeAssertions();
        using var lifetime = new TestLifetime();
        using var service = new UserHostControlService(lifetime, "http://127.0.0.1:12345", NullLogger<UserHostControlService>.Instance, pipeName,
            administration: new HostAdministration(assertions, Tokens()));
        using var timeout = new CancellationTokenSource(TestTimeout);
        await service.StartAsync(timeout.Token);
        try
        {
            HostControlResponse? ok = await UserHostControl.SendAsync(new HostControlRequest("assertion-protector-rotate"),
                PipeResponseTimeout, pipeName, null, timeout.Token);
            Assert.True(ok?.Ok);
            Assert.Equal("v2", ok!.Result!.Value.GetProperty("key_version").GetString());

            HostControlResponse? invalid = await UserHostControl.SendAsync(new HostControlRequest("assertion-key-revoke"),
                PipeResponseTimeout, pipeName, null, timeout.Token);
            Assert.False(invalid?.Ok);
            Assert.Equal("invalid_argument", invalid!.Error);
            Assert.Null(assertions.Revoked);
            Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);
        }
        finally { await service.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task HostWithoutAdministrationRefusesTheCommand()
    {
        string pipeName = "moyai-noadmin-" + Guid.NewGuid().ToString("N");
        using var lifetime = new TestLifetime();
        using var service = new UserHostControlService(lifetime, "http://127.0.0.1:12345", NullLogger<UserHostControlService>.Instance, pipeName);
        using var timeout = new CancellationTokenSource(TestTimeout);
        await service.StartAsync(timeout.Token);
        try
        {
            HostControlResponse? response = await UserHostControl.SendAsync(new HostControlRequest("assertion-key-prepare"),
                PipeResponseTimeout, pipeName, null, timeout.Token);
            Assert.False(response?.Ok);
            Assert.Equal("administration_unavailable", response!.Error);
        }
        finally { await service.StopAsync(timeout.Token); }
    }

    // 全テスト同時実行でPCが重いと制御パイプの応答が15秒を超えることがあるため、余裕を持たせる。
    private static readonly TimeSpan PipeResponseTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(180);

    private static ServiceTokenLifecycleService Tokens() => new(new FakeTokens(), TimeProvider.System);

    private sealed class FakeAssertions : IAssertionAdministration
    {
        public (string Kid, int Overlap, bool Confirmed)? Activated { get; private set; }
        public string? Revoked { get; private set; }
        public Task<AssertionTrustKey> PrepareAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AssertionTrustKey?> GetAsync(string kid, CancellationToken cancellationToken = default) => Task.FromResult<AssertionTrustKey?>(null);
        public Task ActivateAsync(string kid, int overlapSeconds, bool trustDistributionConfirmed, CancellationToken cancellationToken = default)
        {
            Activated = (kid, overlapSeconds, trustDistributionConfirmed);
            return Task.CompletedTask;
        }
        public Task RevokeAsync(string kid, CancellationToken cancellationToken = default) { Revoked = kid; return Task.CompletedTask; }
        public Task<string> RotateProtectorAsync(CancellationToken cancellationToken = default) => Task.FromResult("v2");
        public Task<int> RewrapAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class FakeTokens : IServiceTokenRepository
    {
        public List<ServiceToken> Issued { get; } = [];
        public Task AddAsync(ServiceToken token, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ServiceToken?> FindByTokenAsync(string token, CancellationToken cancellationToken = default) => Task.FromResult<ServiceToken?>(null);
        public Task<ServiceToken?> FindByAudienceAsync(string audience, CancellationToken cancellationToken = default) => Task.FromResult<ServiceToken?>(null);
        public Task UpdateLastUsedAtAsync(Guid id, DateTimeOffset lastUsedAt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task IssueWithEventAsync(ServiceToken token, string actorType, string actorName, CancellationToken cancellationToken = default)
        {
            Issued.Add(token);
            return Task.CompletedTask;
        }
        public Task RotateWithEventAsync(ServiceToken token, string actorType, string actorName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RevokeWithEventAsync(string audience, string actorType, string actorName, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> DeleteExpiredWithEventsAsync(DateTimeOffset now, string actorType, string actorName, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class TestLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _started = new();
        private readonly CancellationTokenSource _stopping = new();
        public TestLifetime() => _started.Cancel();
        public CancellationToken ApplicationStarted => _started.Token;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => _stopping.Token;
        public void StopApplication() => _stopping.Cancel();
        public void Dispose() { _started.Dispose(); _stopping.Dispose(); }
    }
}
