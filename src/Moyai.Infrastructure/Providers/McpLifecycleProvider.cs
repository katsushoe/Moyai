using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Moyai.Application.Authentication;
using Moyai.Application.Lifecycle;
using Moyai.Infrastructure.Authentication;

namespace Moyai.Infrastructure.Providers;

/// <summary>Streamable HTTP MCP経由でLifecycle Providerを呼び出します。</summary>
public sealed class McpLifecycleProvider : ILifecycleProvider
{
    private readonly McpRepositoryProviderOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAssertionIssuer? _issuer;
    private readonly IAssertionAudit? _audit;
    private readonly AssertionCapability? _capability;

    public McpLifecycleProvider(McpRepositoryProviderOptions options, IHttpClientFactory httpClientFactory,
        IAssertionIssuer? issuer = null, IAssertionAudit? audit = null, AssertionCapability? capability = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        options.Validate();
        _options = options;
        _httpClientFactory = httpClientFactory;
        _issuer = issuer;
        _audit = audit;
        _capability = capability;
    }

    public string Name => _options.Name;

    public bool UsesAssertion(LifecycleAction action) =>
        UsesToolAssertion && action is LifecycleAction.ReleaseCreate or LifecycleAction.ReleasePublish or LifecycleAction.ReleaseWithdraw or LifecycleAction.ReleaseRetag;

    public bool UsesWindowsOwnerAuthentication(LifecycleAction action) => _options.UsesWindowsOwnerAuthentication
        && action is LifecycleAction.ReleaseCreate or LifecycleAction.ReleasePublish or LifecycleAction.ReleaseWithdraw or LifecycleAction.ReleaseRetag;

    public async Task<LifecycleResult> ExecuteAsync(LifecycleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.UseWindowsOwnerAuthentication != UsesWindowsOwnerAuthentication(request.Action)
            || request.UseWindowsOwnerAuthentication && request.ServiceToken is not null)
            return new(false, OperationName(request.Action), null, "provider_authentication_mode_mismatch", "Provider authentication mode does not match the request.");
        if (IsKelpie && (request.Action is LifecycleAction.Deploy or LifecycleAction.DeployRollback))
            return await new KelpieLifecycleAdapter(_options, _httpClientFactory, _issuer, _audit)
                .ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            if (_options.UsesUserHost && !UsesToolAssertion && !request.UseWindowsOwnerAuthentication)
                throw new ProviderAuthenticationException("authentication_unavailable");
            await using ToolCaller client = request.UseWindowsOwnerAuthentication ? new WindowsOwnerToolCaller(this)
                : UsesToolAssertion
                ? new AssertionToolCaller(this, request)
                : await LegacyToolCaller.CreateAsync(this, request, cancellationToken).ConfigureAwait(false);
            string operation = OperationName(request.Action);
            if (request.Action == LifecycleAction.ReleaseRetag) return await RetagAsync(client, request, operation, cancellationToken).ConfigureAwait(false);
            var arguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId };
            // Githubieは`project`をRepository IDと一致する場合だけ受け付けます。Moyaiのプロジェクト名は渡しません。
            if (IsGithubie) arguments["project"] = request.RepositoryId;
            Add(arguments, "version", request.Version);
            // Githubieは`tag`省略時にv{version}を導出するため、Release記録のTagを明示して指定Tagへ結び付けます。
            // versionと併用できるのはv{version}だけなので、別名のTagはversionの代わりに名前とdraftを明示します。
            if (IsGithubie && request.Action == LifecycleAction.ReleaseCreate && !string.IsNullOrWhiteSpace(request.TagName)
                && !string.Equals(request.TagName, $"v{request.Version}", StringComparison.Ordinal))
            {
                arguments.Remove("version");
                arguments["tag"] = request.TagName;
                arguments["name"] = request.Version;
                arguments["draft"] = true;
            }
            if (IsGithubie && request.Action == LifecycleAction.ReleaseCreate && request.ArtifactPaths is { Count: > 0 })
            {
                arguments["assets"] = request.ArtifactPaths;
            }
            else
            {
                Add(arguments, IsGithubie ? "artifact_path" : "artifactPath", request.ArtifactPath);
            }
            Add(arguments, "notes", request.Notes);
            string toolName = $"{LifecycleToolPrefix}_{operation}";
            if (request.Action == LifecycleAction.ReleaseCreate)
            {
                LifecycleResult? existing = await ReconcileExistingReleaseAsync(client, request, operation, cancellationToken).ConfigureAwait(false);
                if (existing is not null) return existing;
            }
            if (IsGithubie && request.Action == LifecycleAction.ReleasePublish && request.ProviderReleaseId is long releaseId)
            {
                toolName = "github_release_update";
                arguments.Remove("version");
                arguments.Remove("artifact_path");
                arguments.Remove("assets");
                arguments.Remove("notes");
                arguments["release_id"] = releaseId;
                arguments["name"] = null;
                arguments["body"] = null;
                arguments["prerelease"] = null;
                arguments["draft"] = false;
                // draft公開時にTagが「untagged-…」のまま残らないよう、期待Tagを明示します。
                arguments["tag_name"] = ExpectedTag(request);
            }
            LifecycleResult parsed = await client.CallAsync(toolName, arguments, operation, cancellationToken).ConfigureAwait(false);
            if (IsGithubie && parsed.Ok && request.Action is LifecycleAction.ReleaseCreate or LifecycleAction.ReleasePublish)
                parsed = VerifyTag(parsed, ExpectedTag(request));
            if (IsGithubie && request.Action == LifecycleAction.ReleaseCreate && parsed.ErrorCode == "provider_conflict")
            {
                LifecycleResult? existing = await ReconcileExistingReleaseAsync(client, request, operation, cancellationToken).ConfigureAwait(false);
                if (existing is not null) return existing;
            }
            return parsed;
        }
        catch (UserHostConnectionException exception)
        {
            return new LifecycleResult(false, OperationName(request.Action), null, exception.Code, exception.Code);
        }
        catch (ProviderAuthenticationException exception)
        {
            return new LifecycleResult(false, OperationName(request.Action), null, exception.Code, exception.Code);
        }
        catch (HttpRequestException exception) when (McpRepositoryProvider.IsAuthenticationRejection(exception))
        {
            return new LifecycleResult(false, OperationName(request.Action), null, "provider_authentication_rejected",
                _options.UsesUserHost ? "Provider authentication failed; operation outcome may be unknown. Do not automatically retry." : $"Provider rejected authentication (HTTP {(int)exception.StatusCode!}); the operation was not executed.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LifecycleResult(false, OperationName(request.Action), null, "provider_unavailable", "Provider request timed out; operation outcome may be unknown.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException or ModelContextProtocol.McpException)
        {
            return new LifecycleResult(false, OperationName(request.Action), null, "provider_auth_unavailable", _options.UsesUserHost ? "Provider transport failed; operation outcome may be unknown. Do not automatically retry." : exception.Message);
        }
    }

    private static void Add(Dictionary<string, object?> arguments, string name, string? value)
    {
        if (value is not null) arguments[name] = value;
    }

    /// <summary>Repository ProviderのRelease系Toolは、Capabilityが構成されている場合にTool単位のAssertionを必須とします。</summary>
    private bool UsesToolAssertion => !_options.UsesWindowsOwnerAuthentication && (IsGithubie || IsBuckettie) && _capability is not null;

    private bool IsGithubie => string.Equals(_options.ToolPrefix, "github", StringComparison.OrdinalIgnoreCase);

    private bool IsBuckettie => string.Equals(_options.Name, "buckettie", StringComparison.OrdinalIgnoreCase);

    private bool IsKelpie => string.Equals(_options.Name, "server", StringComparison.OrdinalIgnoreCase)
        || string.Equals(_options.Name, "kelpiessh", StringComparison.OrdinalIgnoreCase);

    private string LifecycleToolPrefix => string.Equals(_options.Name, "buckettie", StringComparison.OrdinalIgnoreCase)
        ? "buckettie"
        : _options.ToolPrefix;

    private async Task<LifecycleResult?> ReconcileExistingReleaseAsync(ToolCaller client, LifecycleRequest request, string operation, CancellationToken cancellationToken)
    {
        string getTool = $"{LifecycleToolPrefix}_release_get";
        var getArguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId, ["version"] = request.Version };
        if (IsGithubie)
        {
            getArguments["project"] = request.RepositoryId;
            if (!string.IsNullOrWhiteSpace(request.TagName)) { getArguments.Remove("version"); getArguments["tag"] = request.TagName; }
        }
        LifecycleResult found = await client.CallAsync(getTool, getArguments, operation, cancellationToken).ConfigureAwait(false);
        if (!found.Ok) return found.ErrorCode == "provider_not_found" ? null : found;
        if (string.IsNullOrWhiteSpace(found.Output)) return Invalid(operation, "Provider release lookup returned no data.");

        try
        {
            using JsonDocument document = JsonDocument.Parse(found.Output);
            if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
                return Invalid(operation, "Provider release lookup returned no data object.");
            List<string> differences = IsGithubie
                ? GithubDifferences(data, request)
                : BuckettieDifferences(data, request);
            LifecycleResult? commitResult = await VerifyCommitAsync(client, request, operation, differences, cancellationToken).ConfigureAwait(false);
            if (commitResult is not null) return commitResult;
            if (differences.Count > 0) return Conflict(operation, found.Output, differences);

            bool published;
            bool draftRelease;
            if (IsGithubie)
            {
                bool hasDraft = data.TryGetProperty("draft", out JsonElement draft);
                published = hasDraft && draft.ValueKind == JsonValueKind.False;
                draftRelease = hasDraft && draft.ValueKind == JsonValueKind.True;
            }
            else
            {
                string? state = data.TryGetProperty("state", out JsonElement stateElement) ? stateElement.GetString() : null;
                published = string.Equals(state, "published", StringComparison.OrdinalIgnoreCase);
                draftRelease = string.Equals(state, "draft", StringComparison.OrdinalIgnoreCase);
            }
            if (!published && !draftRelease) return Invalid(operation, "Provider release state must be draft or published.");
            long? releaseId = data.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) ? value : null;
            if (IsGithubie && draftRelease && releaseId is null) return Invalid(operation, "Githubie draft release must contain an id.");
            return found with { ResourceId = releaseId, AlreadyCompleted = published };
        }
        catch (JsonException exception)
        {
            return Invalid(operation, exception.Message);
        }
    }

    private async Task<LifecycleResult?> VerifyCommitAsync(ToolCaller client, LifecycleRequest request, string operation, List<string> differences, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.CommitHash)) return null;
        string expectedTag = ExpectedTag(request);
        string toolName = IsGithubie ? "github_tag_get" : "bitbucket_tag_get";
        var arguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId, ["tag"] = expectedTag };
        LifecycleResult tagResult = await client.CallAsync(toolName, arguments, operation, cancellationToken).ConfigureAwait(false);
        if (!tagResult.Ok) return tagResult;
        try
        {
            using JsonDocument document = JsonDocument.Parse(tagResult.Output!);
            JsonElement data = document.RootElement.GetProperty("data");
            string property = IsGithubie ? "target_commit_sha" : "target_hash";
            string? actual = data.TryGetProperty(property, out JsonElement commit) ? commit.GetString() : null;
            if (!string.Equals(actual, request.CommitHash, StringComparison.OrdinalIgnoreCase)) differences.Add($"commit expected={request.CommitHash}, actual={actual ?? "missing"}");
            return null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Invalid(operation, exception.Message);
        }
    }

    private static List<string> GithubDifferences(JsonElement data, LifecycleRequest request)
    {
        var differences = new List<string>();
        string expectedTag = ExpectedTag(request);
        string? actualTag = data.TryGetProperty("tag", out JsonElement tag) ? tag.GetString() : null;
        if (!string.Equals(actualTag, expectedTag, StringComparison.OrdinalIgnoreCase)) differences.Add($"tag expected={expectedTag}, actual={actualTag ?? "missing"}");
        string[] expectedAssets = ExpectedAssets(request.ArtifactPaths, request.ArtifactPath);
        string[] actualAssets = data.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array
            ? assets.EnumerateArray().Select(static asset => asset.TryGetProperty("name", out JsonElement name) ? name.GetString() : null).Where(static name => !string.IsNullOrWhiteSpace(name)).Select(static name => name!).Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        if (!expectedAssets.SequenceEqual(actualAssets, StringComparer.OrdinalIgnoreCase)) differences.Add($"artifacts expected=[{string.Join(',', expectedAssets)}], actual=[{string.Join(',', actualAssets)}]");
        return differences;
    }

    private static List<string> BuckettieDifferences(JsonElement data, LifecycleRequest request)
    {
        var differences = new List<string>();
        string? actualVersion = data.TryGetProperty("version", out JsonElement version) ? version.GetString() : null;
        if (!string.Equals(actualVersion, request.Version, StringComparison.Ordinal)) differences.Add($"version expected={request.Version}, actual={actualVersion ?? "missing"}");
        string? expectedArtifact = string.IsNullOrWhiteSpace(request.ArtifactPath) ? null : Path.GetFileName(request.ArtifactPath);
        string? actualArtifact = data.TryGetProperty("artifact_name", out JsonElement artifact) && artifact.ValueKind != JsonValueKind.Null ? artifact.GetString() : null;
        if (!string.Equals(expectedArtifact, actualArtifact, StringComparison.OrdinalIgnoreCase)) differences.Add($"artifact expected={expectedArtifact ?? "none"}, actual={actualArtifact ?? "none"}");
        string? actualNotes = data.TryGetProperty("notes", out JsonElement notes) && notes.ValueKind != JsonValueKind.Null ? notes.GetString() : null;
        if (!string.Equals(request.Notes, actualNotes, StringComparison.Ordinal)) differences.Add("notes differ");
        return differences;
    }

    /// <summary>Githubieの既存Releaseを既存Tagへ付け直し、応答のTagが指定どおりか検証します。</summary>
    private async Task<LifecycleResult> RetagAsync(ToolCaller client, LifecycleRequest request, string operation, CancellationToken cancellationToken)
    {
        if (!IsGithubie) return new(false, operation, null, "provider_capability_missing", $"Provider '{Name}' does not support release retagging.");
        string tagName = request.TagName ?? throw new InvalidOperationException("Retag requires a tag name.");
        long? releaseId = request.ProviderReleaseId;
        if (releaseId is null)
        {
            var getArguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId, ["project"] = request.RepositoryId };
            if (string.IsNullOrWhiteSpace(request.CurrentTagName)) getArguments["version"] = request.Version;
            else getArguments["tag"] = request.CurrentTagName;
            LifecycleResult found = await client.CallAsync("github_release_get", getArguments, operation, cancellationToken).ConfigureAwait(false);
            if (!found.Ok && found.ErrorCode == "provider_not_found" && !string.IsNullOrWhiteSpace(request.Version))
            {
                // 記録のTagとGitHubがずれている場合（Release ID指定で付け直した後など）は、版名のReleaseを一覧から探し直す。
                found = await FindReleaseByNameAsync(client, request, operation, found, cancellationToken).ConfigureAwait(false);
            }
            if (!found.Ok) return found;
            releaseId = found.ResourceId;
            if (releaseId is null) return Invalid(operation, "Provider release lookup returned no release id.");
        }
        var arguments = new Dictionary<string, object?>
        {
            ["repository"] = request.RepositoryId,
            ["release_id"] = releaseId,
            ["name"] = null,
            ["body"] = null,
            ["draft"] = null,
            ["prerelease"] = null,
            ["tag_name"] = tagName,
        };
        LifecycleResult updated = await client.CallAsync("github_release_update", arguments, operation, cancellationToken).ConfigureAwait(false);
        return updated.Ok ? VerifyTag(updated with { ResourceId = releaseId }, tagName) : updated;
    }

    /// <summary>
    /// 記録のTagで見つからないGitHub Releaseを、Release名（Moyaiは版番号を名前にする）で一覧から探します。
    /// 1件だけ一致した場合にそのRelease IDを返し、0件なら元の未検出結果、複数件なら`provider_conflict`を返します。
    /// </summary>
    private static async Task<LifecycleResult> FindReleaseByNameAsync(ToolCaller client, LifecycleRequest request, string operation, LifecycleResult notFound, CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId };
        LifecycleResult listed = await client.CallAsync("github_release_list", arguments, operation, cancellationToken).ConfigureAwait(false);
        if (!listed.Ok) return listed;
        if (string.IsNullOrWhiteSpace(listed.Output)) return Invalid(operation, "Provider release list returned no data.");
        try
        {
            using JsonDocument document = JsonDocument.Parse(listed.Output);
            if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array)
                return Invalid(operation, "Provider release list returned no data array.");
            var matches = data.EnumerateArray()
                .Where(release => release.ValueKind == JsonValueKind.Object
                    && release.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
                    && string.Equals(name.GetString(), request.Version, StringComparison.Ordinal))
                .Select(static release => (
                    Id: release.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) ? value : (long?)null,
                    Tag: release.TryGetProperty("tag", out JsonElement tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null))
                .ToList();
            if (matches.Count == 0) return notFound;
            if (matches.Count > 1)
            {
                return new(false, operation, listed.Output, "provider_conflict",
                    $"Several provider releases are named '{request.Version}' (tags: {string.Join(", ", matches.Select(static match => match.Tag ?? "missing"))}). Retag by providerReleaseId instead.");
            }
            return matches[0].Id is long releaseId
                ? listed with { ResourceId = releaseId }
                : Invalid(operation, "Provider release list returned a release without an id.");
        }
        catch (JsonException exception)
        {
            return Invalid(operation, exception.Message);
        }
    }

    /// <summary>Githubie応答の`data.tag`が期待Tagと異なる場合は、公開済みでも失敗として扱います。</summary>
    internal static LifecycleResult VerifyTag(LifecycleResult result, string expectedTag)
    {
        if (string.IsNullOrWhiteSpace(result.Output)) return result;
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.Output);
            if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("tag", out JsonElement tag) || tag.ValueKind != JsonValueKind.String) return result;
            string? actual = tag.GetString();
            return string.Equals(actual, expectedTag, StringComparison.Ordinal) ? result
                : result with { Ok = false, ErrorCode = "provider_tag_mismatch", ErrorMessage = $"Provider release is bound to tag '{actual}', expected '{expectedTag}'. Use release_retag to bind it to the expected tag." };
        }
        catch (JsonException) { return result; }
    }

    private static string ExpectedTag(LifecycleRequest request) =>
        string.IsNullOrWhiteSpace(request.TagName) ? $"v{request.Version}" : request.TagName;

    private static string[] ExpectedAssets(IReadOnlyList<string>? paths, string? fallback) =>
        (paths ?? (string.IsNullOrWhiteSpace(fallback) ? [] : [fallback]))
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFileName)
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Select(static name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static LifecycleResult Conflict(string operation, string output, IReadOnlyCollection<string> differences) =>
        new(false, operation, output, "provider_conflict", $"Existing Provider release differs: {string.Join("; ", differences)}");

    private static LifecycleResult Invalid(string operation, string detail) =>
        new(false, operation, null, "provider_invalid_response", detail);

    private static string OperationName(LifecycleAction action) => action switch
    {
        LifecycleAction.Build => "build",
        LifecycleAction.BuildClean => "build_clean",
        LifecycleAction.ReleaseCreate => "release_create",
        LifecycleAction.ReleasePublish => "release_publish",
        LifecycleAction.ReleaseWithdraw => "release_withdraw",
        LifecycleAction.ReleaseRetag => "release_retag",
        LifecycleAction.Deploy => "deploy",
        LifecycleAction.DeployRollback => "deploy_rollback",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private abstract class ToolCaller : IAsyncDisposable
    {
        public abstract Task<LifecycleResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, string operation, CancellationToken cancellationToken);

        public abstract ValueTask DisposeAsync();
    }

    /// <summary>署名状態に依存せず、各Toolを検証済みowner接続で実行します。変更要求は再送しません。</summary>
    private sealed class WindowsOwnerToolCaller(McpLifecycleProvider owner) : ToolCaller
    {
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public override async Task<LifecycleResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, string operation, CancellationToken cancellationToken)
        {
            WindowsOwnerSession? session = null;
            bool mutation = !(owner._options.UsesGithubieUserHost ? GithubieOwnerContract.IsRead(tool) : WindowsOwnerContract.IsRead(tool));
            try
            {
                string repository = arguments.TryGetValue("repository", out object? value) && value is string name ? name : string.Empty;
                session = await WindowsOwnerSession.ConnectAsync(owner._options, owner._httpClientFactory, repository, cancellationToken).ConfigureAwait(false);
                CallToolResult response = await session.CallAsync(tool, arguments, cancellationToken).ConfigureAwait(false);
                LifecycleResult parsed = LifecycleProviderResponse.Parse(operation, response);
                string? raw = response.StructuredContent?.GetRawText() ?? response.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text;
                bool unknown = parsed.ResultUnknown || mutation && (McpRepositoryProvider.OwnerOutcomeUnknown(raw, owner._options.UsesGithubieUserHost)
                    || parsed.ErrorCode == "provider_invalid_response" && session.ToolDispatched);
                return parsed with
                {
                    Ok = parsed.Ok && !unknown,
                    Output = session.Redact(parsed.Output),
                    ErrorMessage = session.Redact(parsed.ErrorMessage),
                    ResultUnknown = unknown,
                    ErrorCode = unknown && parsed.ErrorCode is null ? "provider_result_unknown" : parsed.ErrorCode
                };
            }
            catch (ProviderAuthenticationException exception)
            { return new(false, operation, null, exception.Code, exception.Code); }
            catch (Exception exception) when (exception is HttpRequestException or TimeoutException or ModelContextProtocol.McpException
                or OperationCanceledException or UserHostConnectionException or JsonException)
            {
                bool unknown = mutation && session is { ToolDispatched: true, RejectedBeforeDispatch: false };
                string code = session?.PreDispatchErrorCode ?? (unknown ? "provider_result_unknown"
                    : exception is UserHostConnectionException discovery ? discovery.Code : "provider_unavailable");
                return new(false, operation, null, code,
                    unknown ? "Provider operation outcome is unknown; do not automatically retry." : code, ResultUnknown: unknown);
            }
            finally { if (session is not null) await session.DisposeAsync().ConfigureAwait(false); }
        }
    }

    /// <summary>従来方式で1つのMCP接続を共有します。</summary>
    private sealed class LegacyToolCaller : ToolCaller
    {
        private HttpClient? _httpClient;
        private HttpClientTransport? _transport;
        private McpClient? _client;

        public static async Task<LegacyToolCaller> CreateAsync(McpLifecycleProvider owner, LifecycleRequest request, CancellationToken cancellationToken)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (request.ServiceToken is not null) headers["Authorization"] = $"Bearer {request.ServiceToken}";
            var transportOptions = new HttpClientTransportOptions { Endpoint = owner._options.Endpoint!, TransportMode = HttpTransportMode.StreamableHttp, AdditionalHeaders = headers };
            var caller = new LegacyToolCaller();
            try
            {
                caller._httpClient = owner._httpClientFactory.CreateClient(owner.Name);
                caller._transport = new HttpClientTransport(transportOptions, caller._httpClient);
                caller._client = await McpClient.CreateAsync(caller._transport, cancellationToken: cancellationToken).ConfigureAwait(false);
                return caller;
            }
            catch
            {
                await caller.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        public override async Task<LifecycleResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, string operation, CancellationToken cancellationToken)
        {
            CallToolResult result = await _client!.CallToolAsync(tool, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
            return LifecycleProviderResponse.Parse(operation, result);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_client is not null) await _client.DisposeAsync().ConfigureAwait(false);
            if (_transport is not null) await _transport.DisposeAsync().ConfigureAwait(false);
            _httpClient?.Dispose();
        }
    }

    /// <summary>Tool呼び出しごとに専用のAssertionとMCP接続を作成します。静的Tokenへは退避しません。</summary>
    private sealed class AssertionToolCaller(McpLifecycleProvider owner, LifecycleRequest request) : ToolCaller
    {
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public override async Task<LifecycleResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, string operation, CancellationToken cancellationToken)
        {
            LifecycleResult result = await CallOnceAsync(tool, arguments, operation, cancellationToken).ConfigureAwait(false);
            if (owner._options.UsesUserHost || !string.Equals(result.ErrorCode, "auth_assertion_expired", StringComparison.Ordinal)) return result;
            if (request.RevalidateContext is not null && !await request.RevalidateContext(cancellationToken).ConfigureAwait(false))
                return new LifecycleResult(false, operation, null, "auth_project_mismatch", "Authorization context changed.");
            return await CallOnceAsync(tool, arguments, operation, cancellationToken).ConfigureAwait(false);
        }

        private async Task<LifecycleResult> CallOnceAsync(string tool, IReadOnlyDictionary<string, object?> arguments, string operation, CancellationToken cancellationToken)
        {
            AssertionCapability capability = owner._capability!;
            IAssertionIssuer issuer = owner._issuer ?? throw new ProviderAuthenticationException("authentication_unavailable");
            if (request.ProjectId is not Guid projectId || projectId == Guid.Empty || string.IsNullOrWhiteSpace(request.RepositoryUrl))
                throw new ProviderAuthenticationException("auth_project_mismatch");
            if (!capability.ToolScopes.TryGetValue(tool, out string[]? scopes))
                throw new ProviderAuthenticationException("provider_capability_missing");
            var context = new AssertionContext(capability.ProviderId, projectId, RepositoryAssertionPolicy.NormalizeRepository(request.RepositoryUrl),
                tool, scopes, Guid.NewGuid().ToString("N"));
            capability.Require(context);
            using var connection = new ProviderConnection(owner._options, owner._httpClientFactory);
            var transportOptions = new HttpClientTransportOptions { Endpoint = connection.Endpoint, TransportMode = HttpTransportMode.StreamableHttp };
            HttpClient providerClient = connection.Client;
            using var assertionHandler = new AssertionHttpHandler(providerClient, issuer, context, owner._audit);
            using var httpClient = new HttpClient(assertionHandler) { Timeout = Timeout.InfiniteTimeSpan };
            try
            {
                await using var transport = new HttpClientTransport(transportOptions, httpClient);
                await using McpClient client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken).ConfigureAwait(false);
                CallToolResult response = await client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
                LifecycleResult parsed = LifecycleProviderResponse.Parse(operation, response);
                parsed = parsed with { Output = connection.Redact(assertionHandler.Redact(parsed.Output)), ErrorMessage = connection.Redact(assertionHandler.Redact(parsed.ErrorMessage)) };
                if (owner._audit is not null)
                    await owner._audit.WriteAsync(context, assertionHandler.KeyId, parsed.Ok ? "accepted" : parsed.ErrorCode ?? "provider_operation_failed", cancellationToken).ConfigureAwait(false);
                return parsed;
            }
            catch (Exception exception) when (owner._options.UsesUserHost
                && exception is HttpRequestException or TimeoutException or ModelContextProtocol.McpException or OperationCanceledException or UserHostConnectionException)
            {
                bool unknown = connection.ToolDispatched && !connection.OwnerGateRejected
                    && scopes.Any(scope => scope != "repository.read");
                string code = unknown ? "provider_result_unknown" : connection.OwnerGateRejected ? "provider_authentication_rejected"
                    : exception is UserHostConnectionException discovery ? discovery.Code : "provider_unavailable";
                return new LifecycleResult(false, operation, null, code,
                    unknown ? "Provider operation outcome is unknown; do not automatically retry." : code, ResultUnknown: unknown);
            }
        }
    }
}
