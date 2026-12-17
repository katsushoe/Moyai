using System.Net;
using System.Text;
using System.Text.Json;
using Moyai.Application.Providers;
using Moyai.Infrastructure.Providers;

namespace Moyai.Infrastructure.Tests.Authentication;

public sealed class RepositoryTopicsTransportTests
{
    [Fact]
    public async Task GetForwardsOnlyTheRepositoryId()
    {
        using var wire = new Wire();
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsGet));
        Assert.True(raw.Ok, raw.ErrorMessage);
        Assert.Equal("github_repository_topics_get", wire.Tool);
        Assert.Equal(["repository"], wire.Arguments!.Value.EnumerateObject().Select(static item => item.Name));
        RepositoryTopicsResult result = RepositoryTopicsResult.Parse("Cupper", "githubie", RepositoryOperation.TopicsGet, raw);
        Assert.True(result.Ok);
        Assert.Equal("katsushoe", result.Repository!.Owner);
        Assert.Equal("Cupper", result.Repository.Name);
        Assert.Equal(["game", "csharp"], result.Repository.Topics);
    }

    [Theory]
    [InlineData("csharp,windows,2d-game")]
    [InlineData("")]
    public async Task UpdateForwardsTheExactListOnceAndIgnoresReturnedOrder(string list)
    {
        string[] topics = list.Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var wire = new Wire();
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsUpdate, topics));
        Assert.True(raw.Ok, raw.ErrorMessage);
        Assert.Equal("github_repository_topics_update", wire.Tool);
        Assert.Equal(["repository", "topics"], wire.Arguments!.Value.EnumerateObject().Select(static item => item.Name).Order());
        Assert.Equal(topics, wire.Arguments.Value.GetProperty("topics").EnumerateArray().Select(static item => item.GetString()!));
        Assert.Equal(1, wire.ToolCalls);
        RepositoryTopicsResult result = RepositoryTopicsResult.Parse("Cupper", "githubie", RepositoryOperation.TopicsUpdate, raw, topics);
        Assert.True(result.Ok);
        Assert.Equal(topics.Order(), result.Repository!.Topics.Order());
    }

    [Theory]
    [InlineData(false, "true")]
    [InlineData(true, "false")]
    [InlineData(true, "null")]
    public async Task UnadvertisedSupportIsNotDispatched(bool advertise, string capability)
    {
        using var wire = new Wire(advertise, capability);
        foreach (RepositoryProviderRequest request in new[] { Request(RepositoryOperation.TopicsGet), Request(RepositoryOperation.TopicsUpdate, ["x"]) })
        {
            RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(request);
            Assert.False(raw.Ok);
            Assert.Equal("provider_capability_missing", raw.ErrorCode);
            Assert.False(raw.ResultUnknown);
        }
        Assert.Equal(0, wire.ToolCalls);
    }

    [Theory]
    [InlineData("permission_denied")]
    [InlineData("repository_topics_invalid")]
    public async Task ProviderErrorKeepsItsTypedCode(string code)
    {
        using var wire = new Wire(failure: code);
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsUpdate, ["x"]));
        RepositoryTopicsResult result = RepositoryTopicsResult.Parse("Cupper", "githubie", RepositoryOperation.TopicsUpdate, raw, ["x"]);
        Assert.Equal(new RepositoryDescriptionError(code, "not_executed", false, "inspect_configuration"), result.Error);
        Assert.Equal("repository_topics_update", result.Operation);
    }

    [Fact]
    public async Task LostUpdateResponseIsUnknownAndSentOnce()
    {
        using var wire = new Wire(loseResponse: true);
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsUpdate, ["x"]));
        Assert.False(raw.Ok);
        Assert.True(raw.ResultUnknown);
        Assert.Equal(1, wire.ToolCalls);
        RepositoryTopicsResult result = RepositoryTopicsResult.Parse("Cupper", "githubie", RepositoryOperation.TopicsUpdate, raw, ["x"]);
        Assert.Equal("unknown", result.Error!.Outcome);
        Assert.Equal("check_status", result.Error.SuggestedAction);
    }

    [Fact]
    public async Task NonOwnerRoutesAndInvalidInputAreNotContacted()
    {
        using var wire = new Wire();
        var buckettie = new McpRepositoryProvider(new("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await buckettie.ExecuteAsync(Request(RepositoryOperation.TopicsGet) with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        var legacy = new McpRepositoryProvider(new("githubbie", new Uri("http://localhost/mcp"), "github"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await legacy.ExecuteAsync(Request(RepositoryOperation.TopicsUpdate, ["x"]) with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        Assert.Equal("repository_topics_invalid", (await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsUpdate, ["Upper"]))).ErrorCode);
        Assert.Equal("repository_topics_invalid", (await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsUpdate))).ErrorCode);
        Assert.Equal("repository_topics_invalid", (await Owner(wire).ExecuteAsync(Request(RepositoryOperation.TopicsGet, ["x"]))).ErrorCode);
        Assert.Equal(0, wire.Requests);
    }

    [Theory]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","topics":["other"]}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","topics":["x","extra"]}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","topics":[]}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","topics":[1]}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","topics":"x"}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper"}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"","repo":"Cupper","topics":["x"]}}""")]
    [InlineData("""{"ok":false,"data":{"owner":"katsushoe","repo":"Cupper","topics":["x"]}}""")]
    public void UnconfirmedUpdateIsUnknown(string output)
    {
        var raw = new RepositoryProviderResult(true, "repository_topics_update", output, null, null);
        RepositoryTopicsResult result = RepositoryTopicsResult.Parse("Cupper", "githubie", RepositoryOperation.TopicsUpdate, raw, ["x"]);
        Assert.False(result.Ok);
        Assert.Equal(new RepositoryDescriptionError("provider_invalid_response", "unknown", false, "check_status"), result.Error);
    }

    [Theory]
    [InlineData("csharp", true)]
    [InlineData("2d-game", true)]
    [InlineData("a--b-", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("-game", false)]
    [InlineData("CSharp", false)]
    [InlineData("c_sharp", false)]
    [InlineData("two words", false)]
    [InlineData("日本語", false)]
    public void TopicValidation(string? topic, bool valid) => Assert.Equal(valid, RepositoryTopicsResult.IsValidTopics([topic]));

    [Fact]
    public void TopicListLimitsFollowGitHub()
    {
        Assert.True(RepositoryTopicsResult.IsValidTopics([]));
        Assert.False(RepositoryTopicsResult.IsValidTopics(null));
        Assert.True(RepositoryTopicsResult.IsValidTopics([new string('t', 50)]));
        Assert.False(RepositoryTopicsResult.IsValidTopics([new string('t', 51)]));
        Assert.True(RepositoryTopicsResult.IsValidTopics(Enumerable.Range(0, 20).Select(static index => $"t{index}").ToArray()));
        Assert.False(RepositoryTopicsResult.IsValidTopics(Enumerable.Range(0, 21).Select(static index => $"t{index}").ToArray()));
        Assert.False(RepositoryTopicsResult.IsValidTopics(["same", "same"]));
    }

    private static RepositoryProviderRequest Request(RepositoryOperation operation, string[]? topics = null) => new("Cupper", @"E:\Workspace\Projects\Cupper",
        "https://github.com/katsushoe/Cupper.git", null, operation, null, null, ProviderRepositoryId: "cupper", UseWindowsOwnerAuthentication: true,
        RepositoryTopics: topics);

    private static McpRepositoryProvider Owner(Wire wire) => new(new McpRepositoryProviderOptions("githubie", null, "github")
    {
        AuthenticationMode = "windows_owner",
        ConnectionMode = "githubie_user_host_v1",
        RuntimeExecutable = Path.GetFullPath("Githubie.Server.exe"),
        RuntimeSha256 = new string('A', 64),
        ConnectionResolver = (_, _) => new UserHostConnection(new Uri("http://127.0.0.1:54321/mcp"), Convert.ToBase64String(new byte[32]), "00000000000000000000000000000001"),
    }, new Factory(wire));

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Wire(bool advertise = true, string capability = "true", bool loseResponse = false, string? failure = null) : HttpMessageHandler
    {
        private static readonly string[] ToolNames = ["get_version", "github_provider_capabilities", "github_repository_topics_get", "github_repository_topics_update"];
        public int Requests { get; private set; }
        public int ToolCalls { get; private set; }
        public string? Tool { get; private set; }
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
                "initialize" => new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "topics-fixture", version = "1" } },
                "tools/list" => new { tools = ToolNames.Select(static name => new { name, inputSchema = new { type = "object" } }) },
                _ => Call(root.GetProperty("params")),
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }), Encoding.UTF8, "application/json") };
        }

        private object Call(JsonElement parameters)
        {
            string tool = parameters.GetProperty("name").GetString()!;
            string payload;
            if (tool == "get_version") payload = "{\"ok\":true,\"data\":\"2.2.7.0\"}";
            else if (tool == "github_provider_capabilities")
            {
                string operations = advertise ? "\"github_repository_topics_get\",\"github_repository_topics_update\"" : "\"github_repository_status\"";
                payload = """{"ok":true,"data":{"repository_registered":true,"repository_topics":CAPABILITY,"authentication":{"integration_mode":"windows_owner","direct_connection":"unrestricted","owner_authentication":{"version":1,"mode":"windows_owner","transport":"user_host_schema1","principal":"windows_owner","assertion_required":false,"project_binding_required":false,"legacy_token_required":false,"credential_header":"X-Githubie-Session","generation_header":"X-Githubie-Generation","operations":[OPS]}}}}"""
                    .Replace("OPS", operations, StringComparison.Ordinal).Replace("CAPABILITY", capability, StringComparison.Ordinal);
            }
            else
            {
                ToolCalls++;
                Tool = tool;
                Arguments = parameters.GetProperty("arguments").Clone();
                if (loseResponse) throw new HttpRequestException("Response lost after update.");
                string[] topics = tool == "github_repository_topics_update"
                    ? Arguments.Value.GetProperty("topics").EnumerateArray().Select(static item => item.GetString()!).Reverse().ToArray() : ["game", "csharp"];
                payload = failure is not null
                    ? $$$"""{"ok":false,"operation":"repository_topics_update","repository":"cupper","data":null,"error":{"code":"{{{failure}}}","message":"denied"}}"""
                    : JsonSerializer.Serialize(new
                    {
                        ok = true,
                        operation = tool[7..],
                        repository = "cupper",
                        data = new { owner = "katsushoe", repo = "Cupper", topics },
                        error = (object?)null,
                    });
            }
            return new { isError = false, content = Array.Empty<object>(), structuredContent = JsonSerializer.Deserialize<JsonElement>(payload) };
        }
    }
}
