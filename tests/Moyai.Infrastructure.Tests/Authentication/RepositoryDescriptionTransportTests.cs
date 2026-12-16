using System.Net;
using System.Text;
using System.Text.Json;
using Moyai.Application.Providers;
using Moyai.Infrastructure.Providers;

namespace Moyai.Infrastructure.Tests.Authentication;

public sealed class RepositoryDescriptionTransportTests
{
    [Fact]
    public async Task GetForwardsOnlyTheRepositoryId()
    {
        using var wire = new Wire();
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionGet));
        Assert.True(raw.Ok, raw.ErrorMessage);
        Assert.Equal("github_repository_description_get", wire.Tool);
        Assert.Equal(["repository"], wire.Arguments!.Value.EnumerateObject().Select(static item => item.Name));
        Assert.Equal("cupper", wire.Arguments.Value.GetProperty("repository").GetString());
        RepositoryDescriptionResult result = RepositoryDescriptionResult.Parse("Cupper", "githubie", RepositoryOperation.DescriptionGet, raw);
        Assert.True(result.Ok);
        Assert.Equal(new RepositoryDescriptionState("katsushoe", "Cupper", "main", "Current text"), result.Repository);
    }

    [Theory]
    [InlineData("New text")]
    [InlineData("")]
    public async Task UpdateForwardsTheExactDescriptionOnce(string description)
    {
        using var wire = new Wire();
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, description));
        Assert.True(raw.Ok, raw.ErrorMessage);
        Assert.Equal("github_repository_description_update", wire.Tool);
        Assert.Equal(description, wire.Arguments!.Value.GetProperty("description").GetString());
        Assert.Equal(1, wire.ToolCalls);
        RepositoryDescriptionResult result = RepositoryDescriptionResult.Parse("Cupper", "githubie", RepositoryOperation.DescriptionUpdate, raw, description);
        Assert.True(result.Ok);
        Assert.Equal(description.Length == 0 ? null : description, result.Repository!.Description);
    }

    [Fact]
    public async Task ToolMissingFromOwnerOperationsIsNotDispatched()
    {
        using var wire = new Wire(advertise: false);
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, "x"));
        Assert.False(raw.Ok);
        Assert.Equal("provider_capability_missing", raw.ErrorCode);
        Assert.False(raw.ResultUnknown);
        Assert.Equal(0, wire.ToolCalls);
    }

    [Fact]
    public async Task ProviderErrorKeepsItsTypedCode()
    {
        using var wire = new Wire(failure: "permission_denied");
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, "x"));
        Assert.Equal("permission_denied", raw.ErrorCode);
        Assert.False(raw.ResultUnknown);
        RepositoryDescriptionResult result = RepositoryDescriptionResult.Parse("Cupper", "githubie", RepositoryOperation.DescriptionUpdate, raw, "x");
        Assert.Equal(new RepositoryDescriptionError("permission_denied", "not_executed", false, "inspect_configuration"), result.Error);
    }

    [Fact]
    public async Task LostUpdateResponseIsUnknownAndSentOnce()
    {
        using var wire = new Wire(loseResponse: true);
        RepositoryProviderResult raw = await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, "x"));
        Assert.False(raw.Ok);
        Assert.True(raw.ResultUnknown);
        Assert.Equal(1, wire.ToolCalls);
        RepositoryDescriptionResult result = RepositoryDescriptionResult.Parse("Cupper", "githubie", RepositoryOperation.DescriptionUpdate, raw, "x");
        Assert.Equal("unknown", result.Error!.Outcome);
        Assert.Equal("check_status", result.Error.SuggestedAction);
    }

    [Fact]
    public async Task NonOwnerRoutesAndInvalidInputAreNotContacted()
    {
        using var wire = new Wire();
        var buckettie = new McpRepositoryProvider(new("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await buckettie.ExecuteAsync(Request(RepositoryOperation.DescriptionGet) with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        var legacy = new McpRepositoryProvider(new("githubbie", new Uri("http://localhost/mcp"), "github"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await legacy.ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, "x") with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        Assert.Equal("repository_description_invalid", (await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, "a\nb"))).ErrorCode);
        Assert.Equal("repository_description_invalid", (await Owner(wire).ExecuteAsync(Request(RepositoryOperation.DescriptionUpdate, null))).ErrorCode);
        Assert.Equal(0, wire.Requests);
    }

    [Theory]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","description":"Other"}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"katsushoe","repo":"Cupper","description":1}}""")]
    [InlineData("""{"ok":true,"data":{"owner":"","repo":"Cupper","description":"x"}}""")]
    [InlineData("""{"ok":true,"data":{"repo":"Cupper","description":"x"}}""")]
    [InlineData("""{"ok":false,"data":{"owner":"katsushoe","repo":"Cupper","description":"x"}}""")]
    public void UnconfirmedUpdateIsUnknown(string output)
    {
        var raw = new RepositoryProviderResult(true, "repository_description_update", output, null, null);
        RepositoryDescriptionResult result = RepositoryDescriptionResult.Parse("Cupper", "githubie", RepositoryOperation.DescriptionUpdate, raw, "x");
        Assert.False(result.Ok);
        Assert.Equal(new RepositoryDescriptionError("provider_invalid_response", "unknown", false, "check_status"), result.Error);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("Plain text with 日本語", true)]
    [InlineData(null, false)]
    [InlineData("tab\there", false)]
    [InlineData("line\nbreak", false)]
    public void DescriptionValidation(string? value, bool valid) => Assert.Equal(valid, RepositoryDescriptionResult.IsValidDescription(value));

    [Fact]
    public void DescriptionLengthFollowsGitHubLimit()
    {
        Assert.True(RepositoryDescriptionResult.IsValidDescription(new string('d', 350)));
        Assert.False(RepositoryDescriptionResult.IsValidDescription(new string('d', 351)));
    }

    private static RepositoryProviderRequest Request(RepositoryOperation operation, string? description = null) => new("Cupper", @"E:\Workspace\Projects\Cupper",
        "https://github.com/katsushoe/Cupper.git", null, operation, null, null, ProviderRepositoryId: "cupper", UseWindowsOwnerAuthentication: true,
        RepositoryDescription: description);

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

    private sealed class Wire(bool advertise = true, bool loseResponse = false, string? failure = null) : HttpMessageHandler
    {
        private static readonly string[] ToolNames = ["get_version", "github_provider_capabilities", "github_repository_description_get", "github_repository_description_update"];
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
                "initialize" => new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "description-fixture", version = "1" } },
                "tools/list" => new { tools = ToolNames.Select(static name => new { name, inputSchema = new { type = "object" } }) },
                _ => Call(root.GetProperty("params")),
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }), Encoding.UTF8, "application/json") };
        }

        private object Call(JsonElement parameters)
        {
            string tool = parameters.GetProperty("name").GetString()!;
            string payload;
            if (tool == "get_version") payload = "{\"ok\":true,\"data\":\"2.2.6.4\"}";
            else if (tool == "github_provider_capabilities")
            {
                string operations = advertise ? "\"github_repository_description_get\",\"github_repository_description_update\"" : "\"github_repository_status\"";
                payload = """{"ok":true,"data":{"repository_registered":true,"authentication":{"integration_mode":"windows_owner","direct_connection":"unrestricted","owner_authentication":{"version":1,"mode":"windows_owner","transport":"user_host_schema1","principal":"windows_owner","assertion_required":false,"project_binding_required":false,"legacy_token_required":false,"credential_header":"X-Githubie-Session","generation_header":"X-Githubie-Generation","operations":[OPS]}}}}"""
                    .Replace("OPS", operations, StringComparison.Ordinal);
            }
            else
            {
                ToolCalls++;
                Tool = tool;
                Arguments = parameters.GetProperty("arguments").Clone();
                if (loseResponse) throw new HttpRequestException("Response lost after update.");
                string description = tool == "github_repository_description_update" ? Arguments.Value.GetProperty("description").GetString()! : "Current text";
                payload = failure is not null
                    ? $$$"""{"ok":false,"operation":"repository_description_update","repository":"cupper","data":null,"error":{"code":"{{{failure}}}","message":"denied"}}"""
                    : JsonSerializer.Serialize(new
                    {
                        ok = true,
                        operation = tool[7..],
                        repository = "cupper",
                        data = new { owner = "katsushoe", repo = "Cupper", default_branch = "main", description = description.Length == 0 ? null : description },
                        error = (object?)null,
                    });
            }
            return new { isError = false, content = Array.Empty<object>(), structuredContent = JsonSerializer.Deserialize<JsonElement>(payload) };
        }
    }
}
