using System.Net;
using System.Text;
using System.Text.Json;
using Moyai.Application.Providers;
using Moyai.Infrastructure.Providers;

namespace Moyai.Infrastructure.Tests.Authentication;

public sealed class RepositoryCreateTransportTests
{
    private static readonly RepositoryCreateInput Input = new("kotodamaspecguard", "katsushoe", "KotodamaSpecGuard", Description: "Spec guard plugin",
        LocalRoot: @"F:\Workspace\Projects\KotodamaSpecGuard");

    [Fact]
    public async Task ForwardsExactProviderContractWithPrivateDefault()
    {
        using var wire = new Wire();
        RepositoryProviderResult result = await Owner(wire).ExecuteAsync(Request(Input));
        Assert.True(result.Ok, result.ErrorMessage);
        Assert.Equal("repository_create", result.Operation);
        JsonElement arguments = wire.Arguments!.Value;
        Assert.Equal(["commit_author_email", "commit_author_name", "description", "local_root", "name", "owner", "repository", "visibility"],
            arguments.EnumerateObject().Select(static item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal("kotodamaspecguard", arguments.GetProperty("repository").GetString());
        Assert.Equal("private", arguments.GetProperty("visibility").GetString());
        Assert.Equal(@"F:\Workspace\Projects\KotodamaSpecGuard", arguments.GetProperty("local_root").GetString());
        Assert.Equal(1, wire.CreateCalls);
    }

    [Fact]
    public async Task OptionalValuesAreOmittedInsteadOfGuessed()
    {
        using var wire = new Wire();
        Assert.True((await Owner(wire).ExecuteAsync(Request(Input with { Description = null, LocalRoot = null, Visibility = "public" }))).Ok);
        JsonElement arguments = wire.Arguments!.Value;
        Assert.Equal("public", arguments.GetProperty("visibility").GetString());
        foreach (string name in new[] { "description", "local_root", "develop_branch", "main_branch", "commit_author_name", "commit_author_email" })
            Assert.False(arguments.TryGetProperty(name, out _), name);
    }

    [Theory]
    [InlineData("missing_capability", "provider_capability_missing")]
    [InlineData("registered_absent", "provider_repository_id_in_use")]
    [InlineData("registered_true", "provider_repository_id_in_use")]
    [InlineData("capabilities_not_found", "provider_capability_missing")]
    public async Task UnprovenCreationIsNeverDispatched(string capabilityMode, string expected)
    {
        using var wire = new Wire(capabilityMode);
        RepositoryProviderResult result = await Owner(wire).ExecuteAsync(Request(Input));
        Assert.False(result.Ok);
        Assert.Equal(expected, result.ErrorCode);
        Assert.False(result.ResultUnknown);
        Assert.Equal(0, wire.CreateCalls);
    }

    [Theory]
    [InlineData("repository_already_exists")]
    [InlineData("permission_denied")]
    [InlineData("authentication_failed")]
    [InlineData("approval_denied")]
    [InlineData("remote_already_configured")]
    [InlineData("token_unavailable")]
    public async Task ProviderErrorsKeepTheirCodes(string code)
    {
        using var wire = new Wire(failure: code);
        RepositoryProviderResult result = await Owner(wire).ExecuteAsync(Request(Input));
        Assert.Equal(code, result.ErrorCode);
        Assert.False(result.ResultUnknown);
        Assert.Equal(1, wire.CreateCalls);
    }

    [Fact]
    public async Task LostResponseIsUnknownAndSentOnce()
    {
        using var wire = new Wire(loseResponse: true);
        RepositoryProviderResult result = await Owner(wire).ExecuteAsync(Request(Input));
        Assert.False(result.Ok);
        Assert.True(result.ResultUnknown);
        Assert.Equal(1, wire.CreateCalls);
    }

    [Fact]
    public async Task NonOwnerRoutesAreNotContacted()
    {
        using var wire = new Wire();
        var buckettie = new McpRepositoryProvider(new("buckettie", new Uri("http://localhost/mcp"), "bitbucket"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await buckettie.ExecuteAsync(Request(Input) with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        var legacy = new McpRepositoryProvider(new("githubbie", new Uri("http://localhost/mcp"), "github"), new Factory(wire));
        Assert.Equal("provider_capability_missing", (await legacy.ExecuteAsync(Request(Input) with { UseWindowsOwnerAuthentication = false })).ErrorCode);
        Assert.Equal(0, wire.Requests);
    }

    [Theory]
    [InlineData("{\"data\":{\"repository_create\":true,\"repository_registered\":false}}", true, true)]
    [InlineData("{\"data\":{\"repository_create\":true}}", true, false)]
    [InlineData("{\"data\":{\"repository_create\":\"true\",\"repository_registered\":\"false\"}}", false, false)]
    [InlineData("invalid", false, false)]
    [InlineData(null, false, false)]
    public void CapabilityAndUnregisteredMustBeExplicitBooleans(string? json, bool create, bool unregistered)
    {
        Assert.Equal(create, RepositoryProviderContract.SupportsRepositoryCreate(json));
        Assert.Equal(unregistered, RepositoryProviderContract.ReportsUnregisteredRepository(json));
    }

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public void InvalidInputIsRejected(RepositoryCreateInput input) => Assert.ThrowsAny<ArgumentException>(input.Validate);

    public static TheoryData<RepositoryCreateInput> InvalidInputs => new()
    {
        Input with { RepositoryId = "" },
        Input with { RepositoryId = "-bad" },
        Input with { RepositoryId = "1repo" },
        Input with { RepositoryId = "kotodama-spec-guard" },
        Input with { RepositoryId = "kotodama_spec" },
        Input with { RepositoryId = "kotodama.spec" },
        Input with { RepositoryId = new string('a', 129) },
        Input with { Owner = "kat.sushoe" },
        Input with { Owner = new string('a', 40) },
        Input with { Name = "repo.git" },
        Input with { Name = "bad name" },
        Input with { Visibility = "internal" },
        Input with { Description = new string('d', 351) },
        Input with { LocalRoot = @"relative\path" },
        Input with { DevelopBranch = "bad..branch" },
        Input with { MainBranch = "" },
    };

    private static RepositoryProviderRequest Request(RepositoryCreateInput input) => new("Display", input.LocalRoot ?? "", "", null,
        RepositoryOperation.RepositoryCreate, null, null, GitUserName: "Moyai Test", GitUserEmail: "moyai@example.invalid",
        ProviderRepositoryId: input.RepositoryId, UseWindowsOwnerAuthentication: true, RepositoryCreate: input);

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

    private sealed class Wire(string capabilityMode = "ok", bool loseResponse = false, string? failure = null) : HttpMessageHandler
    {
        private static readonly string[] ToolNames = ["get_version", "github_provider_capabilities", "github_repository_create"];
        public int Requests { get; private set; }
        public int CreateCalls { get; private set; }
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
                "initialize" => new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "create-fixture", version = "1" } },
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
            {
                payload = capabilityMode == "capabilities_not_found"
                    ? """{"ok":false,"data":null,"error":{"code":"repository_not_found","message":"Repository is not registered."}}"""
                    : """{"ok":true,"data":{"repository_create":FLAG,REGISTERED"authentication":{"integration_mode":"windows_owner","direct_connection":"unrestricted","owner_authentication":{"version":1,"mode":"windows_owner","transport":"user_host_schema1","principal":"windows_owner","assertion_required":false,"project_binding_required":false,"legacy_token_required":false,"credential_header":"X-Githubie-Session","generation_header":"X-Githubie-Generation","operations":["github_repository_create"]}}}}"""
                        .Replace("FLAG", capabilityMode == "missing_capability" ? "false" : "true", StringComparison.Ordinal)
                        .Replace("REGISTERED", capabilityMode switch { "registered_absent" => "", "registered_true" => "\"repository_registered\":true,", _ => "\"repository_registered\":false," }, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal("github_repository_create", tool);
                CreateCalls++;
                Arguments = parameters.GetProperty("arguments").Clone();
                if (loseResponse) throw new HttpRequestException("Response lost after create.");
                payload = failure is null
                    ? """{"ok":true,"data":{"repository_id":"kotodamaspecguard","github_owner":"katsushoe","github_repo":"KotodamaSpecGuard","private":true,"html_url":"https://github.com/katsushoe/KotodamaSpecGuard","registered":true}}"""
                    : $$$"""{"ok":false,"error":{"code":"{{{failure}}}","outcome":"failed"}}""";
            }
            return new { isError = false, content = Array.Empty<object>(), structuredContent = JsonSerializer.Deserialize<JsonElement>(payload) };
        }
    }
}
