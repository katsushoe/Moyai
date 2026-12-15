using System.Net;
using System.Text;
using System.Text.Json;
using Moyai.Application.Lifecycle;
using Moyai.Infrastructure.Providers;

namespace Moyai.Infrastructure.Tests.Providers;

public sealed class LifecycleProviderTransportTests
{
    [Theory]
    [InlineData("githubbie", "github", "github", "artifact_path", true, LifecycleAction.ReleaseCreate, "release_create")]
    [InlineData("githubbie", "github", "github", "artifact_path", true, LifecycleAction.ReleasePublish, "release_publish")]
    [InlineData("buckettie", "bitbucket", "buckettie", "artifactPath", false, LifecycleAction.ReleaseCreate, "release_create")]
    [InlineData("buckettie", "bitbucket", "buckettie", "artifactPath", false, LifecycleAction.ReleasePublish, "release_publish")]
    public async Task ReleaseOperationsUseProviderSpecificContract(string name, string toolPrefix, string lifecyclePrefix, string artifactProperty, bool includesProject, LifecycleAction action, string operation)
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions(name, new Uri("http://localhost/mcp"), toolPrefix), new ClientFactory(client));
        var request = new LifecycleRequest("Moyai", "source", null, action, "1.2.2", "artifact.msi", "notes", null);

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        Assert.Equal($"{lifecyclePrefix}_{operation}", handler.CalledTool);
        JsonElement arguments = handler.Arguments!.Value;
        Assert.Equal("Moyai", arguments.GetProperty("repository").GetString());
        Assert.Equal("1.2.2", arguments.GetProperty("version").GetString());
        Assert.Equal("notes", arguments.GetProperty("notes").GetString());
        Assert.Equal("artifact.msi", arguments.GetProperty(artifactProperty).GetString());
        Assert.Equal(includesProject, arguments.TryGetProperty("project", out _));
        Assert.False(arguments.TryGetProperty(artifactProperty == "artifact_path" ? "artifactPath" : "artifact_path", out _));
    }

    [Fact]
    public async Task ReleasePublishPropagatesProviderBusinessFailure()
    {
        using var handler = new ProviderHandler(ok: false);
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleasePublish, "1.2.2", null, null, null));

        Assert.False(result.Ok);
        Assert.Equal("provider_not_found", result.ErrorCode);
        Assert.Contains("release_not_found", result.ErrorMessage);
    }

    [Theory]
    [InlineData("githubbie", "github")]
    [InlineData("buckettie", "bitbucket")]
    public async Task ReleaseUsesProviderMappingWithoutChangingProjectLabel(string name, string prefix)
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions(name, new Uri("http://localhost/mcp"), prefix), new ClientFactory(client));
        var request = new LifecycleRequest("Display_Project", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", null, null, null, ProviderRepositoryId: "provider-id");

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        Assert.Equal("provider-id", handler.Arguments!.Value.GetProperty("repository").GetString());
        // Githubie accepts `project` only when it equals the repository ID, so the Moyai project name is never sent.
        if (prefix == "github") Assert.Equal("provider-id", handler.Arguments.Value.GetProperty("project").GetString());
        Assert.Equal("Display_Project", request.Project);
    }

    [Fact]
    public async Task GithubReleaseCreatePassesEveryArtifact()
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));
        var request = new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", "installer.msi", "notes", null, ["installer.msi", "checksums.txt"]);

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        JsonElement arguments = handler.Arguments!.Value;
        Assert.Equal(["installer.msi", "checksums.txt"], arguments.GetProperty("assets").EnumerateArray().Select(static item => item.GetString()));
        Assert.False(arguments.TryGetProperty("artifact_path", out _));
    }

    [Fact]
    public async Task BuckettieReleaseCreateKeepsSingleArtifactContract()
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new ClientFactory(client));
        var request = new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", "installer.msi", "notes", null, ["installer.msi", "checksums.txt"]);

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        Assert.Equal("buckettie_release_create", handler.CalledTool);
        JsonElement arguments = handler.Arguments!.Value;
        Assert.Equal("installer.msi", arguments.GetProperty("artifactPath").GetString());
        Assert.False(arguments.TryGetProperty("artifact_path", out _));
        Assert.False(arguments.TryGetProperty("assets", out _));
    }

    [Fact]
    public async Task GithubReleasePublishUsesStableReleaseId()
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));
        var request = new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleasePublish, "1.2.3", "installer.msi", "notes", null, ["installer.msi"], 383033902);

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        Assert.Equal("github_release_update", handler.CalledTool);
        Assert.Equal(383033902, handler.Arguments!.Value.GetProperty("release_id").GetInt64());
        Assert.False(handler.Arguments.Value.GetProperty("draft").GetBoolean());
        Assert.Equal(JsonValueKind.Null, handler.Arguments.Value.GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, handler.Arguments.Value.GetProperty("body").ValueKind);
        Assert.Equal(JsonValueKind.Null, handler.Arguments.Value.GetProperty("prerelease").ValueKind);
        Assert.False(handler.Arguments.Value.TryGetProperty("artifact_path", out _));
        Assert.Equal("v1.2.3", handler.Arguments.Value.GetProperty("tag_name").GetString());
    }

    [Theory]
    [InlineData("githubbie", "github", "{\"ok\":true,\"data\":{\"tag\":\"v1.2.3\",\"draft\":false,\"id\":42,\"assets\":[{\"name\":\"artifact.msi\"}]}}")]
    [InlineData("buckettie", "bitbucket", "{\"ok\":true,\"data\":{\"version\":\"1.2.3\",\"state\":\"published\",\"artifact_name\":\"artifact.msi\",\"notes\":\"notes\"}}")]
    public async Task ExistingPublishedReleaseIsReturnedAsCompleted(string name, string prefix, string existingRelease)
    {
        using var handler = new ProviderHandler(existingRelease: existingRelease);
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions(name, new Uri("http://localhost/mcp"), prefix), new ClientFactory(client));
        var request = new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", "artifact.msi", "notes", null, ["artifact.msi"]);

        LifecycleResult result = await provider.ExecuteAsync(request);

        Assert.True(result.Ok);
        Assert.True(result.AlreadyCompleted);
        string calledTool = Assert.IsType<string>(handler.CalledTool);
        Assert.EndsWith("release_get", calledTool, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExistingGithubDraftReturnsStableReleaseId()
    {
        const string existing = "{\"ok\":true,\"data\":{\"tag\":\"v1.2.3\",\"draft\":true,\"id\":42,\"assets\":[{\"name\":\"artifact.msi\"}]}}";
        using var handler = new ProviderHandler(existingRelease: existing);
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", "artifact.msi", null, null, ["artifact.msi"]));

        Assert.True(result.Ok);
        Assert.False(result.AlreadyCompleted);
        Assert.Equal(42, result.ResourceId);
    }

    [Fact]
    public async Task ExistingReleaseArtifactMismatchReturnsDiagnosticConflict()
    {
        const string existing = "{\"ok\":true,\"data\":{\"tag\":\"v1.2.3\",\"draft\":false,\"id\":42,\"assets\":[{\"name\":\"other.msi\"}]}}";
        using var handler = new ProviderHandler(existingRelease: existing);
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", "artifact.msi", null, null, ["artifact.msi"]));

        Assert.False(result.Ok);
        Assert.Equal("provider_conflict", result.ErrorCode);
        Assert.Contains("artifacts", result.ErrorMessage);
    }

    [Fact]
    public async Task ExistingReleaseCommitMismatchReturnsDiagnosticConflict()
    {
        const string existing = "{\"ok\":true,\"data\":{\"tag\":\"v1.2.3\",\"draft\":false,\"id\":42,\"assets\":[]}}";
        const string tag = "{\"ok\":true,\"data\":{\"target_commit_sha\":\"other\"}}";
        using var handler = new ProviderHandler(existingRelease: existing, tagResult: tag);
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", null, null, null, CommitHash: "expected"));

        Assert.False(result.Ok);
        Assert.Equal("provider_conflict", result.ErrorCode);
        Assert.Contains("commit", result.ErrorMessage);
    }

    [Fact]
    public async Task GithubReleaseCreateBindsTheRecordedTag()
    {
        using var handler = new ProviderHandler(mutationResult: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"release-1.2.3\",\"draft\":true}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseCreate, "1.2.3", null, "日本語の本文", null, TagName: "release-1.2.3"));

        Assert.True(result.Ok);
        (string getTool, JsonElement getArguments) = handler.Calls[0];
        Assert.Equal("github_release_get", getTool);
        Assert.Equal("release-1.2.3", getArguments.GetProperty("tag").GetString());
        Assert.False(getArguments.TryGetProperty("version", out _));
        (string createTool, JsonElement createArguments) = handler.Calls[^1];
        Assert.Equal("github_release_create", createTool);
        Assert.Equal("release-1.2.3", createArguments.GetProperty("tag").GetString());
        Assert.False(createArguments.TryGetProperty("version", out _));
        Assert.Equal("1.2.3", createArguments.GetProperty("name").GetString());
        Assert.True(createArguments.GetProperty("draft").GetBoolean());
        Assert.Equal("日本語の本文", createArguments.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task GithubReleasePublishRejectsAnUnexpectedTag()
    {
        using var handler = new ProviderHandler(mutationResult: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"untagged-6295c7f12d279da9cc06\",\"draft\":false}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleasePublish, "1.2.3", null, null, null, ProviderReleaseId: 42));

        Assert.False(result.Ok);
        Assert.Equal("provider_tag_mismatch", result.ErrorCode);
        Assert.Contains("untagged-6295c7f12d279da9cc06", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GithubRetagByReleaseIdUpdatesOnlyTheTag()
    {
        using var handler = new ProviderHandler(mutationResult: "{\"ok\":true,\"data\":{\"id\":461702878,\"tag\":\"v3.2.11.0\",\"draft\":false}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, null, null, null, null, ProviderReleaseId: 461702878, TagName: "v3.2.11.0"));

        Assert.True(result.Ok);
        Assert.Equal("release_retag", result.Operation);
        Assert.Equal(461702878, result.ResourceId);
        (string tool, JsonElement arguments) = Assert.Single(handler.Calls);
        Assert.Equal("github_release_update", tool);
        Assert.Equal(461702878, arguments.GetProperty("release_id").GetInt64());
        Assert.Equal("v3.2.11.0", arguments.GetProperty("tag_name").GetString());
        foreach (string unchanged in new[] { "name", "body", "draft", "prerelease" })
            Assert.Equal(JsonValueKind.Null, arguments.GetProperty(unchanged).ValueKind);
    }

    [Fact]
    public async Task GithubRetagByVersionLooksUpTheCurrentTag()
    {
        using var handler = new ProviderHandler(existingRelease: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"v1.2.3\",\"draft\":false}}",
            mutationResult: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"release-1.2.3\",\"draft\":false}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, "1.2.3", null, null, null, TagName: "release-1.2.3", CurrentTagName: "v1.2.3"));

        Assert.True(result.Ok);
        Assert.Equal(2, handler.Calls.Count);
        Assert.Equal("v1.2.3", handler.Calls[0].Arguments.GetProperty("tag").GetString());
        Assert.Equal(42, handler.Calls[1].Arguments.GetProperty("release_id").GetInt64());
    }

    [Fact]
    public async Task GithubRetagByVersionFindsTheReleaseByNameWhenTheRecordedTagIsStale()
    {
        using var handler = new ProviderHandler(
            listResult: "{\"ok\":true,\"data\":[{\"id\":7,\"tag\":\"v1.0.0\",\"name\":\"1.0.0\"},{\"id\":42,\"tag\":\"release-1.2.3-b\",\"name\":\"1.2.3\"}]}",
            mutationResult: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"release-1.2.3\",\"draft\":false}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, "1.2.3", null, null, null, TagName: "release-1.2.3", CurrentTagName: "release-1.2.3-a"));

        Assert.True(result.Ok);
        Assert.Equal(["github_release_get", "github_release_list", "github_release_update"], handler.Calls.Select(static call => call.Tool));
        Assert.Equal(42, handler.Calls[2].Arguments.GetProperty("release_id").GetInt64());
        Assert.Equal(42, result.ResourceId);
    }

    [Fact]
    public async Task GithubRetagByVersionRejectsSeveralReleasesWithTheSameName()
    {
        using var handler = new ProviderHandler(
            listResult: "{\"ok\":true,\"data\":[{\"id\":41,\"tag\":\"a\",\"name\":\"1.2.3\"},{\"id\":42,\"tag\":\"b\",\"name\":\"1.2.3\"}]}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, "1.2.3", null, null, null, TagName: "release-1.2.3", CurrentTagName: "stale"));

        Assert.False(result.Ok);
        Assert.Equal("provider_conflict", result.ErrorCode);
        Assert.DoesNotContain(handler.Calls, static call => call.Tool == "github_release_update");
    }

    [Fact]
    public async Task GithubRetagByVersionKeepsNotFoundWhenNoReleaseHasTheName()
    {
        using var handler = new ProviderHandler(listResult: "{\"ok\":true,\"data\":[{\"id\":7,\"tag\":\"v1.0.0\",\"name\":\"1.0.0\"}]}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, "1.2.3", null, null, null, TagName: "release-1.2.3", CurrentTagName: "stale"));

        Assert.False(result.Ok);
        Assert.Equal("provider_not_found", result.ErrorCode);
        Assert.DoesNotContain(handler.Calls, static call => call.Tool == "github_release_update");
    }

    [Fact]
    public async Task GithubRetagFailsWhenTheProviderKeepsAnotherTag()
    {
        using var handler = new ProviderHandler(mutationResult: "{\"ok\":true,\"data\":{\"id\":42,\"tag\":\"v1.2.3\",\"draft\":false}}");
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("githubbie", new Uri("http://localhost/mcp"), "github"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, null, null, null, null, ProviderReleaseId: 42, TagName: "release-1.2.3"));

        Assert.False(result.Ok);
        Assert.Equal("provider_tag_mismatch", result.ErrorCode);
    }

    [Fact]
    public async Task BuckettieRetagIsNotSupported()
    {
        using var handler = new ProviderHandler();
        using var client = new HttpClient(handler);
        var provider = new McpLifecycleProvider(new McpRepositoryProviderOptions("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new ClientFactory(client));

        LifecycleResult result = await provider.ExecuteAsync(new LifecycleRequest("Moyai", "source", null, LifecycleAction.ReleaseRetag, "1.2.3", null, null, null, TagName: "v1.2.3"));

        Assert.False(result.Ok);
        Assert.Equal("provider_capability_missing", result.ErrorCode);
        Assert.Empty(handler.Calls);
    }

    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class ProviderHandler(bool ok = true, string? existingRelease = null, string? tagResult = null, string? mutationResult = null, string? listResult = null) : HttpMessageHandler
    {
        public List<(string Tool, JsonElement Arguments)> Calls { get; } = [];
        public string? CalledTool { get; private set; }
        public JsonElement? Arguments { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using JsonDocument document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("id", out JsonElement id)) return new HttpResponseMessage(HttpStatusCode.Accepted);
            string? method = root.GetProperty("method").GetString();
            object result;
            if (method == "server/discover") result = new { supportedVersions = new[] { "2026-07-28" }, capabilities = new { tools = new { } }, ttlMs = 0, cacheScope = "private" };
            else if (method == "initialize") result = new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "test-provider", version = "1.0" } };
            else
            {
                string calledTool = root.GetProperty("params").GetProperty("name").GetString()
                    ?? throw new InvalidOperationException("Tool name is required.");
                CalledTool = calledTool;
                Arguments = root.GetProperty("params").GetProperty("arguments").Clone();
                Calls.Add((calledTool, Arguments.Value));
                string payload;
                if (calledTool.EndsWith("release_get", StringComparison.Ordinal))
                {
                    payload = existingRelease ?? JsonSerializer.Serialize(new { ok = false, data = (object?)null, error = new { code = "release_not_found", message = "Release was not found." } });
                }
                else if (calledTool.EndsWith("release_list", StringComparison.Ordinal))
                {
                    payload = listResult ?? JsonSerializer.Serialize(new { ok = true, data = Array.Empty<object>() });
                }
                else if (calledTool.EndsWith("tag_get", StringComparison.Ordinal))
                {
                    payload = tagResult ?? JsonSerializer.Serialize(new { ok = true, data = new { target_commit_sha = "expected", target_hash = "expected" } });
                }
                else if (mutationResult is not null)
                {
                    payload = mutationResult;
                }
                else
                {
                    payload = JsonSerializer.Serialize(new { ok, data = ok ? "published" : null, error = ok ? null : new { code = "release_not_found", message = "Release was not found." } });
                }
                result = new { isError = false, content = new[] { new { type = "text", text = payload } } };
            }
            string json = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
