using System.Net;
using System.Text;
using System.Text.Json;
using Moyai.Application.Authentication;
using Moyai.Application.Providers;
using Moyai.Infrastructure.Providers;

namespace Moyai.Infrastructure.Tests.Authentication;

public sealed class RepositoryMergeTransportTests
{
    private const string Head = "0123456789abcdef0123456789abcdef01234567";
    private const string Source = "89abcdef0123456789abcdef0123456789abcdef";
    private static readonly RepositoryMergeInput Input = new("develop", Head.ToUpperInvariant(), "remote_branch", "origin/main", Source, "never", "Merge main",
        [new("README.md", "current"), new("docs/a.md", "content", "resolved\n")]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForwardsExactProviderContract(bool owner)
    {
        await using var run = await Run.CreateAsync(owner);
        RepositoryProviderResult result = await run.ExecuteAsync(Input);
        Assert.True(result.Ok, result.ErrorMessage);
        Assert.Equal("repository_merge", result.Operation);
        Assert.Contains("commit_sha", result.Output!, StringComparison.Ordinal);
        JsonElement arguments = run.Wire.Arguments!.Value;
        Assert.Equal(["branch", "expected_head", "expected_source_sha", "fast_forward", "message", "repository", "resolutions", "source", "source_kind"],
            arguments.EnumerateObject().Select(static item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal("registered", arguments.GetProperty("repository").GetString());
        Assert.Equal(Head, arguments.GetProperty("expected_head").GetString());
        Assert.Equal("origin/main", arguments.GetProperty("source").GetString());
        JsonElement resolutions = arguments.GetProperty("resolutions");
        Assert.Equal("current", resolutions[0].GetProperty("choice").GetString());
        Assert.Equal(JsonValueKind.Null, resolutions[0].GetProperty("content").ValueKind);
        Assert.Equal("resolved\n", resolutions[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task OptionalValuesAreOmittedInsteadOfGuessed()
    {
        await using var run = await Run.CreateAsync(owner: true);
        Assert.True((await run.ExecuteAsync(Input with { Message = null, Resolutions = null })).Ok);
        Assert.False(run.Wire.Arguments!.Value.TryGetProperty("message", out _));
        Assert.False(run.Wire.Arguments!.Value.TryGetProperty("resolutions", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingCapabilityNeverDispatches(bool owner)
    {
        await using var run = await Run.CreateAsync(owner, supported: false);
        RepositoryProviderResult result = await run.ExecuteAsync(Input);
        Assert.Equal("provider_capability_missing", result.ErrorCode);
        Assert.False(result.ResultUnknown);
        Assert.Equal(0, run.Wire.MergeCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostResponseIsUnknownAndSentOnce(bool owner)
    {
        await using var run = await Run.CreateAsync(owner, loseResponse: true);
        RepositoryProviderResult result = await run.ExecuteAsync(Input);
        Assert.False(result.Ok);
        Assert.True(result.ResultUnknown);
        Assert.Equal(1, run.Wire.MergeCalls);
    }

    [Fact]
    public async Task ConflictPreservesCodeAndConflictedPaths()
    {
        await using var run = await Run.CreateAsync(owner: true, failure: "merge_conflict");
        RepositoryProviderResult result = await run.ExecuteAsync(Input);
        Assert.Equal("merge_conflict", result.ErrorCode);
        Assert.False(result.ResultUnknown);
        using JsonDocument detail = JsonDocument.Parse(result.ErrorMessage!);
        Assert.Equal("README.md", detail.RootElement.GetProperty("error").GetProperty("candidates")[0].GetString());
        Assert.Equal(1, run.Wire.MergeCalls);
    }

    [Theory]
    [InlineData("protected_branch", "failed", false)]
    [InlineData("working_tree_dirty", "not_executed", false)]
    [InlineData("expected_source_mismatch", "not_executed", false)]
    [InlineData("commit_result_unknown", "unknown", true)]
    public void TypedErrorAndOutcomeArePreserved(string code, string outcome, bool unknown)
    {
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(new { ok = false, error = new { code, outcome } }));
        RepositoryProviderResult parsed = RepositoryProviderResponse.Parse(RepositoryOperation.RepositoryMerge, new() { StructuredContent = document.RootElement.Clone() });
        Assert.Equal(code, parsed.ErrorCode);
        Assert.Equal(unknown, parsed.ResultUnknown);
    }

    [Theory]
    [InlineData("{\"data\":{\"repository_merge\":true}}", true)]
    [InlineData("{\"data\":{\"pr_merge\":true}}", false)]
    [InlineData("{\"data\":{\"repository_merge\":\"true\"}}", false)]
    [InlineData("invalid", false)]
    [InlineData(null, false)]
    public void CapabilityMustBeExplicitBoolean(string? json, bool expected) =>
        Assert.Equal(expected, RepositoryProviderContract.SupportsRepositoryMerge(json));

    [Fact]
    public async Task BuckettieIsNotContacted()
    {
        using var wire = new Wire(true, false, null);
        var provider = new McpRepositoryProvider(new("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new Factory(wire));
        RepositoryProviderResult result = await provider.ExecuteAsync(Request(Input));
        Assert.Equal("provider_capability_missing", result.ErrorCode);
        Assert.Equal(0, wire.Requests);
    }

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public void InvalidInputIsRejected(RepositoryMergeInput input) => Assert.ThrowsAny<ArgumentException>(input.Validate);

    public static TheoryData<RepositoryMergeInput> InvalidInputs => new()
    {
        Input with { Branch = " " },
        Input with { ExpectedHead = "0123456" },
        Input with { ExpectedSourceSha = "main" },
        Input with { SourceKind = "auto" },
        Input with { SourceKind = "commit" },
        Input with { FastForward = "" },
        Input with { Message = "" },
        Input with { Resolutions = [new("a", "ours")] },
        Input with { Resolutions = [new("a", "content")] },
        Input with { Resolutions = [new("a", "source", "text")] },
        Input with { Resolutions = [new("a", "source"), new("a", "current")] },
    };

    private static RepositoryProviderRequest Request(RepositoryMergeInput input) => new("Display", "source", "https://github.com/example/repo.git", null,
        RepositoryOperation.RepositoryMerge, null, null, ProviderRepositoryId: "registered", RepositoryMerge: input);

    private sealed class Run : IAsyncDisposable
    {
        private readonly AssertionFixture _fixture = new();
        private RepositoryProviderRequest _request = null!;
        private McpRepositoryProvider _provider = null!;
        public Wire Wire { get; private set; } = null!;

        public static async Task<Run> CreateAsync(bool owner, bool supported = true, bool loseResponse = false, string? failure = null)
        {
            var run = new Run { Wire = new Wire(supported, loseResponse, failure) };
            await run._fixture.InitializeAsync();
            AssertionContext context = run._fixture.Context with { Tool = "github_repository_merge", Scopes = ["repository.commit"] };
            if (owner)
            {
                var options = new McpRepositoryProviderOptions("githubie", null, "github")
                {
                    AuthenticationMode = "windows_owner",
                    ConnectionMode = "githubie_user_host_v1",
                    RuntimeExecutable = Path.GetFullPath("Githubie.Server.exe"),
                    RuntimeSha256 = new string('A', 64),
                    ConnectionResolver = (_, _) => new UserHostConnection(new Uri("http://127.0.0.1:54321/mcp"), Convert.ToBase64String(new byte[32]), "00000000000000000000000000000001"),
                };
                run._provider = new McpRepositoryProvider(options, new Factory(run.Wire));
                run._request = Request(Input) with { UseWindowsOwnerAuthentication = true };
            }
            else
            {
                run._provider = new McpRepositoryProvider(new("githubbie", new Uri("http://localhost/mcp"), "github"), new Factory(run.Wire), run._fixture.Issuer,
                    new("githubie", "githubie", "1", "ES256", true, new Dictionary<string, string[]> { [context.Tool] = ["repository.commit"] }));
                run._request = Request(Input) with { ProjectId = context.Project, OperationId = context.OperationId, UseAssertion = true };
            }
            return run;
        }

        public Task<RepositoryProviderResult> ExecuteAsync(RepositoryMergeInput input) => _provider.ExecuteAsync(_request with { RepositoryMerge = input });

        public async ValueTask DisposeAsync()
        {
            Wire.Dispose();
            await _fixture.DisposeAsync();
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Wire(bool supported, bool loseResponse, string? failure) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public int MergeCalls { get; private set; }
        private static readonly string[] ToolNames = ["get_version", "github_repository_merge"];

        public JsonElement? Arguments { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (request.Method != HttpMethod.Post) return new(HttpStatusCode.MethodNotAllowed);
            using JsonDocument document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("id", out JsonElement id)) return new(HttpStatusCode.Accepted);
            object result = root.GetProperty("method").GetString() switch
            {
                "server/discover" => new { supportedVersions = new[] { "2026-07-28" }, capabilities = new { tools = new { } }, ttlMs = 0, cacheScope = "private" },
                "initialize" => new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "merge-fixture", version = "1" } },
                "tools/list" => new { tools = ToolNames.Select(static name => new { name, inputSchema = new { type = "object" } }) },
                _ => Call(root.GetProperty("params")),
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }), Encoding.UTF8, "application/json") };
        }

        private object Call(JsonElement parameters)
        {
            string tool = parameters.GetProperty("name").GetString()!;
            string payload;
            if (tool == "get_version") payload = "{\"ok\":true,\"data\":\"2.2.6.0\"}";
            else if (tool == "github_provider_capabilities")
                payload = """{"ok":true,"data":{"repository_merge":FLAG,"pr_merge":true,"authentication":{"integration_mode":"windows_owner","direct_connection":"unrestricted","owner_authentication":{"version":1,"mode":"windows_owner","transport":"user_host_schema1","principal":"windows_owner","assertion_required":false,"project_binding_required":false,"legacy_token_required":false,"credential_header":"X-Githubie-Session","generation_header":"X-Githubie-Generation","operations":["github_repository_merge"]}}}}""".Replace("FLAG", supported ? "true" : "false", StringComparison.Ordinal);
            else
            {
                Assert.Equal("github_repository_merge", tool);
                MergeCalls++;
                Arguments = parameters.GetProperty("arguments").Clone();
                if (loseResponse) throw new HttpRequestException("Response lost after merge.");
                payload = failure is null
                    ? """{"ok":true,"data":{"branch":"develop","commit_sha":"0123456789abcdef0123456789abcdef01234567","parents":[],"fast_forward":false}}"""
                    : $$$"""{"ok":false,"error":{"code":"{{{failure}}}","outcome":"not_executed","candidates":["README.md"]}}""";
            }
            return new { isError = false, content = Array.Empty<object>(), structuredContent = JsonSerializer.Deserialize<JsonElement>(payload) };
        }
    }
}
