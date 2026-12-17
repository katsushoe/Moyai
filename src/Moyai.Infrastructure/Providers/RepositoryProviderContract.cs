using System.Text.Json;
using Moyai.Application.Providers;

namespace Moyai.Infrastructure.Providers;

/// <summary>GithubieとBuckettieに共通するRepository Provider Tool契約です。</summary>
public static class RepositoryProviderContract
{
    public static string ToolName(string toolPrefix, RepositoryOperation operation) => operation switch
    {
        RepositoryOperation.ProviderVersion => "get_version",
        RepositoryOperation.PullRequestCreate => $"{toolPrefix}_pr_create",
        RepositoryOperation.PullRequestPublishCreate => "github_pr_publish_create",
        RepositoryOperation.PullRequestPublishStatus => "github_pr_publish_status",
        RepositoryOperation.PullRequestGet => $"{toolPrefix}_pr_get",
        RepositoryOperation.PullRequestMerge => $"{toolPrefix}_pr_merge",
        RepositoryOperation.BranchCreateLocal when string.Equals(toolPrefix, "github", StringComparison.OrdinalIgnoreCase) => "github_local_branch_create",
        RepositoryOperation.BranchSwitch when string.Equals(toolPrefix, "bitbucket", StringComparison.OrdinalIgnoreCase) => "buckettie_branch_switch",
        _ => $"{toolPrefix}_{OperationName(operation)}",
    };

    public static IReadOnlyDictionary<string, object?> Arguments(string toolPrefix, RepositoryProviderRequest request, bool supportsRemoteResolution = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        var arguments = new Dictionary<string, object?> { ["repository"] = request.RepositoryId };
        if (request.Operation == RepositoryOperation.ProviderVersion) arguments.Clear();
        if (request.Operation is RepositoryOperation.PullRequestPublishCreate or RepositoryOperation.PullRequestPublishStatus)
        {
            if (toolPrefix != "github") throw new ArgumentException("Publication requires Githubie.");
            string operationId = request.Publication?.OperationId ?? request.PublicationOperationId ?? "";
            PullRequestPublicationInput.ValidateOperationId(operationId);
            arguments["operation_id"] = Guid.Parse(operationId).ToString("D");
            if (request.Operation == RepositoryOperation.PullRequestPublishCreate)
            {
                PullRequestPublicationInput input = request.Publication ?? throw new ArgumentException("Publication input required.");
                input.Validate();
                arguments["source_branch"] = input.SourceBranch;
                arguments["destination_branch"] = input.DestinationBranch;
                arguments["expected_source_sha"] = input.ExpectedSourceSha.ToLowerInvariant();
                arguments["title"] = input.Title;
                arguments["description"] = input.Description;
                arguments["draft"] = input.Draft;
            }
            return arguments;
        }
        if (request.Operation is RepositoryOperation.BranchProtectionGet or RepositoryOperation.BranchProtectionUpdate or RepositoryOperation.BranchProtectionDelete)
        {
            if (toolPrefix != "github") throw new ArgumentException("Hosting protection contract is not enabled for this Provider.");
            BranchProtectionEdit.ValidateBranch(request.Branch);
            arguments["branch"] = request.Branch;
            if (request.Operation == RepositoryOperation.BranchProtectionUpdate)
            {
                BranchProtectionEdit edit = request.ProtectionEdit ?? throw new ArgumentException("Edit required.");
                edit.Validate();
                arguments["edit"] = edit;
                arguments["create_if_missing"] = request.CreateProtectionIfMissing;
            }
        }
        if (request.Operation is RepositoryOperation.PullRequestGet or RepositoryOperation.PullRequestMerge)
        {
            if (toolPrefix != "github") throw new ArgumentException("PR state contract is not enabled for this Provider.");
            long id = request.PullRequestMerge?.PullRequestId ?? request.PullRequestRead?.PullRequestId ?? 0;
            new PullRequestReadInput(id).Validate();
            if (id > int.MaxValue) throw new ArgumentException("Githubie PR ID must fit Int32.");
            arguments["pull_request_number"] = id;
            if (request.Operation == RepositoryOperation.PullRequestMerge)
            {
                PullRequestMergeInput input = request.PullRequestMerge ?? throw new ArgumentException("Merge input is required.");
                input.Validate();
                if (input.Strategy == "fast_forward") throw new ArgumentException("Githubie does not support fast_forward.");
                arguments["merge_strategy"] = input.Strategy == "repository_default" ? null : input.Strategy;
                arguments["message"] = input.Message;
                arguments["expected_source_commit_sha"] = input.ExpectedSourceCommit;
            }
        }
        if (request.Operation == RepositoryOperation.RepositoryCreate)
        {
            if (toolPrefix != "github") throw new ArgumentException("Repository creation contract is not enabled for this Provider.");
            RepositoryCreateInput input = request.RepositoryCreate ?? throw new ArgumentException("Repository creation input is required.");
            input.Validate();
            arguments["repository"] = input.RepositoryId;
            arguments["owner"] = input.Owner;
            arguments["name"] = input.Name;
            arguments["visibility"] = input.Visibility ?? "private";
            if (input.Description is not null) arguments["description"] = input.Description;
            if (input.LocalRoot is not null) arguments["local_root"] = input.LocalRoot;
            if (input.DevelopBranch is not null) arguments["develop_branch"] = input.DevelopBranch;
            if (input.MainBranch is not null) arguments["main_branch"] = input.MainBranch;
            if (input.LocalRoot is not null && !string.IsNullOrWhiteSpace(request.GitUserName) && !string.IsNullOrWhiteSpace(request.GitUserEmail))
            {
                arguments["commit_author_name"] = request.GitUserName;
                arguments["commit_author_email"] = request.GitUserEmail;
            }
            return arguments;
        }
        if (request.Operation is RepositoryOperation.DescriptionGet or RepositoryOperation.DescriptionUpdate)
        {
            if (toolPrefix != "github") throw new ArgumentException("Repository description contract is not enabled for this Provider.");
            if (request.Operation == RepositoryOperation.DescriptionUpdate)
            {
                if (!RepositoryDescriptionResult.IsValidDescription(request.RepositoryDescription)) throw new ArgumentException("Description is invalid.");
                arguments["description"] = request.RepositoryDescription;
            }
            else if (request.RepositoryDescription is not null) throw new ArgumentException("Description belongs to update only.");
            if (request.RepositoryTopics is not null) throw new ArgumentException("Topics belong to the topics update only.");
            return arguments;
        }
        if (request.Operation is RepositoryOperation.TopicsGet or RepositoryOperation.TopicsUpdate)
        {
            if (toolPrefix != "github") throw new ArgumentException("Repository topics contract is not enabled for this Provider.");
            if (request.Operation == RepositoryOperation.TopicsUpdate)
            {
                if (!RepositoryTopicsResult.IsValidTopics(request.RepositoryTopics)) throw new ArgumentException("Topics are invalid.");
                arguments["topics"] = request.RepositoryTopics;
            }
            else if (request.RepositoryTopics is not null) throw new ArgumentException("Topics belong to update only.");
            if (request.RepositoryDescription is not null) throw new ArgumentException("Description belongs to the description update only.");
            return arguments;
        }
        if (request.Operation == RepositoryOperation.RepositoryMerge)
        {
            if (toolPrefix != "github") throw new ArgumentException("Local merge contract is not enabled for this Provider.");
            RepositoryMergeInput input = request.RepositoryMerge ?? throw new ArgumentException("Merge input is required.");
            input.Validate();
            arguments["branch"] = input.Branch;
            arguments["expected_head"] = input.ExpectedHead.ToLowerInvariant();
            arguments["source_kind"] = input.SourceKind;
            arguments["source"] = input.Source;
            arguments["expected_source_sha"] = input.ExpectedSourceSha.ToLowerInvariant();
            arguments["fast_forward"] = input.FastForward;
            if (input.Message is not null) arguments["message"] = input.Message;
            if (input.Resolutions is { Count: > 0 })
                arguments["resolutions"] = input.Resolutions.Select(static item => new Dictionary<string, string?> { ["path"] = item.Path, ["choice"] = item.Choice, ["content"] = item.Content }).ToArray();
            return arguments;
        }
        if (request.Operation == RepositoryOperation.SettingsUpdate) arguments["changes"] = request.SettingsChanges?.Values ?? throw new ArgumentException("Settings changes are required.", nameof(request));
        if (request.Operation == RepositoryOperation.PullRequestCreate)
        {
            PullRequestInput input = request.PullRequest ?? throw new ArgumentException("PR input is required.", nameof(request));
            input.Validate();
            bool github = string.Equals(toolPrefix, "github", StringComparison.OrdinalIgnoreCase);
            arguments[github ? "source_branch" : "sourceBranch"] = input.SourceBranch;
            arguments[github ? "destination_branch" : "destinationBranch"] = input.DestinationBranch;
            arguments["title"] = input.Title;
            arguments["description"] = input.Description;
            arguments["draft"] = input.Draft;
        }
        if (supportsRemoteResolution && SupportsRemoteArgument(toolPrefix, request.Operation) && !string.IsNullOrWhiteSpace(request.RemoteName)) arguments["remote"] = request.RemoteName;
        if (request.Operation == RepositoryOperation.Commit) arguments["message"] = request.Message;
        if (request.Operation == RepositoryOperation.CommitSelected)
        {
            arguments["message"] = request.Message;
            arguments["expected_head"] = request.ExpectedHead ?? string.Empty;
            arguments["patch"] = request.Patch;
        }
        if (request.Operation == RepositoryOperation.StashPush)
        {
            arguments["message"] = request.Message;
            arguments["paths"] = request.Paths;
        }
        if (request.Operation is RepositoryOperation.StashApply or RepositoryOperation.StashDrop)
            arguments[string.Equals(toolPrefix, "github", StringComparison.OrdinalIgnoreCase) ? "stash_id" : "stashId"] = request.StashId;
        if (request.Operation is RepositoryOperation.BranchCreate or RepositoryOperation.BranchDelete or RepositoryOperation.BranchSwitch or RepositoryOperation.BranchCreateLocal) arguments["branch"] = request.Branch;
        if (request.Operation is RepositoryOperation.BranchCreate or RepositoryOperation.BranchCreateLocal) arguments["source"] = request.BranchSource;
        if (request.Operation is RepositoryOperation.TagCreate or RepositoryOperation.TagDelete or RepositoryOperation.TagPush) arguments["tag"] = request.Tag;
        if (request.Operation == RepositoryOperation.TagCreate)
        {
            arguments["source"] = request.BranchSource;
            if (string.Equals(toolPrefix, "github", StringComparison.OrdinalIgnoreCase)) arguments["message"] = null;
        }
        if (request.Operation == RepositoryOperation.StashPush && request.Paths is null) arguments.Remove("paths");
        return arguments;
    }

    public static string OperationName(RepositoryOperation operation) => operation.ContractName();

    /// <summary>ホスティング保護の明示capabilityだけを受理します。</summary>
    public static bool SupportsBranchProtection(string? output, RepositoryOperation operation)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            string flag = operation == RepositoryOperation.BranchProtectionGet ? "branch_protection_read" : "branch_protection_write";
            return document.RootElement.GetProperty("ok").ValueKind == JsonValueKind.True
                && document.RootElement.GetProperty("data").GetProperty(flag).ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>PRの明示能力を確認し、作成や他操作の能力から推測しません。</summary>
    public static bool SupportsPullRequestState(string? output, bool merge)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            JsonElement root = document.RootElement;
            JsonElement data = root.GetProperty("data");
            return root.GetProperty("ok").ValueKind == JsonValueKind.True
                && data.GetProperty("pr_get").ValueKind == JsonValueKind.True
                && (!merge || data.GetProperty("pr_merge").ValueKind == JsonValueKind.True);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>Provider別の明示PR作成capabilityだけを確認します。</summary>
    public static bool SupportsPullRequestCreate(string toolPrefix, string? output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            JsonElement data = document.RootElement.GetProperty("data");
            if (string.Equals(toolPrefix, "bitbucket", StringComparison.OrdinalIgnoreCase))
                return data.GetProperty("operations").GetProperty("pr_create").ValueKind == JsonValueKind.True;
            return string.Equals(toolPrefix, "github", StringComparison.OrdinalIgnoreCase) && data.GetProperty("pr_create").ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>専用のlocal branch作成能力だけを受理し、remote branch能力へ代替しません。</summary>
    public static bool SupportsLocalBranchCreate(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement data = document.RootElement.GetProperty("data");
            return data.TryGetProperty("local_branch_create", out JsonElement supported) && supported.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>作成の明示capabilityと、指定IDが未登録であるという明示表示の両方を求めます。</summary>
    public static bool SupportsRepositoryCreate(string? output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            JsonElement data = document.RootElement.GetProperty("data");
            return data.GetProperty("repository_create").ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>機能一覧が指定IDを未登録と明示した場合だけtrueです。項目がない場合は登録済みとみなします。</summary>
    public static bool ReportsUnregisteredRepository(string? output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            JsonElement data = document.RootElement.GetProperty("data");
            return data.TryGetProperty("repository_registered", out JsonElement registered) && registered.ValueKind == JsonValueKind.False;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>ローカルmergeの明示capabilityだけを受理し、PRマージやcommitの能力から推測しません。</summary>
    public static bool SupportsRepositoryMerge(string? output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output ?? "null");
            return document.RootElement.GetProperty("data").GetProperty("repository_merge").ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>local branch作成の型付きProviderエラーコードを情報を落とさず保持します。</summary>
    public static string NormalizeLocalBranchError(string? detail)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(detail ?? "null");
            JsonElement code = document.RootElement.GetProperty("error").GetProperty("code");
            if (code.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(code.GetString())) return code.GetString()!;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return NormalizeErrorCode(detail); }
        return NormalizeErrorCode(detail);
    }

    /// <summary>明示的なbranch切替能力だけを受理し、未指定や型不正では拒否します。</summary>
    public static bool SupportsBranchSwitch(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement data = document.RootElement.GetProperty("data");
            if (data.TryGetProperty("operations", out JsonElement operations)
                && operations.ValueKind == JsonValueKind.Object && operations.TryGetProperty("branch_switch", out JsonElement operation))
                return operation.ValueKind == JsonValueKind.True;
            return data.TryGetProperty("branch_switch", out JsonElement supported) && supported.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>branch切替で利用者が判断するProviderの識別可能な拒否理由を保持します。</summary>
    public static string NormalizeBranchSwitchError(string? detail)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(detail ?? "null");
            string? code = document.RootElement.GetProperty("error").GetProperty("code").GetString();
            if (code is "working_tree_dirty" or "branch_not_found" or "invalid_ref" or "branch_switch_invalid_ref"
                or "policy_rejected" or "protected_branch" or "forbidden" or "repository_not_allowed" or "branch_not_allowed" or "permission_denied") return code;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return NormalizeErrorCode(detail); }
        return NormalizeErrorCode(detail);
    }

    /// <summary>合意した設定Capabilityキーだけを確認します。</summary>
    public static bool SupportsSettings(string? output, RepositoryOperation operation, string toolPrefix = "github")
    {
        string key = operation == RepositoryOperation.SettingsGet ? "repository_settings_read" : "repository_settings_update";
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement data = document.RootElement.GetProperty("data");
            if (string.Equals(toolPrefix, "bitbucket", StringComparison.OrdinalIgnoreCase))
                return data.GetProperty("operations").GetProperty(key).ValueKind == JsonValueKind.True;
            return data.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>Providerの共通Capability応答がstash操作を明示対応している場合だけtrueを返します。</summary>
    public static bool SupportsStashOperation(string? output, RepositoryOperation operation)
    {
        (string operationName, string githubProperty) = operation switch
        {
            RepositoryOperation.StashPush => ("repository_stash_push", "repository_stash_push"),
            RepositoryOperation.StashList => ("repository_stash_list", "repository_stash_list"),
            RepositoryOperation.StashApply => ("repository_stash_apply", "repository_stash_apply"),
            RepositoryOperation.StashDrop => ("repository_stash_drop", "repository_stash_drop"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out JsonElement data)
                || data.ValueKind != JsonValueKind.Object) return false;
            if (data.TryGetProperty("operations", out JsonElement operations)
                && operations.ValueKind == JsonValueKind.Object
                && operations.TryGetProperty(operationName, out JsonElement supported)
                && supported.ValueKind is JsonValueKind.True or JsonValueKind.False) return supported.GetBoolean();
            return data.TryGetProperty(githubProperty, out JsonElement githubSupported)
                && githubSupported.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Providerが選択commitを明示対応している場合だけtrueを返します。</summary>
    public static bool SupportsSelectedCommit(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out JsonElement data)
                || data.ValueKind != JsonValueKind.Object) return false;
            if (data.TryGetProperty("operations", out JsonElement operations)
                && operations.ValueKind == JsonValueKind.Object
                && operations.TryGetProperty("repository_commit_selected", out JsonElement supported)
                && supported.ValueKind is JsonValueKind.True or JsonValueKind.False) return supported.GetBoolean();
            return data.TryGetProperty("repository_commit_selected", out JsonElement githubSupported)
                && githubSupported.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>remote引数を受け取る既存のProvider操作かを返します。</summary>
    public static bool SupportsRemoteArgument(string toolPrefix, RepositoryOperation operation) =>
        operation == RepositoryOperation.Status
        || operation == RepositoryOperation.CommitSelected
        || ((operation is RepositoryOperation.Commit or RepositoryOperation.Diff) && string.Equals(toolPrefix, "bitbucket", StringComparison.OrdinalIgnoreCase));

    public static bool SupportsRemoteResolution(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("remote_resolution", out JsonElement resolution) && resolution.ValueKind == JsonValueKind.Object
                && resolution.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int versionNumber) && versionNumber == 1
                && resolution.TryGetProperty("mode", out JsonElement mode) && mode.ValueKind == JsonValueKind.String
                && string.Equals(mode.GetString(), "repository_url", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string NormalizeErrorCode(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return "provider_operation_failed";
        try
        {
            using JsonDocument document = JsonDocument.Parse(detail);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out JsonElement error)
                && error.ValueKind == JsonValueKind.Object)
            {
                if (error.TryGetProperty("retryable", out JsonElement retryableElement)
                    && retryableElement.ValueKind == JsonValueKind.True) return "provider_retryable_failure";
                if (error.TryGetProperty("code", out JsonElement codeElement)
                    && codeElement.ValueKind == JsonValueKind.String) return NormalizeKnownCode(codeElement.GetString());
            }
        }
        catch (JsonException)
        {
            return NormalizeTextError(detail);
        }
        return NormalizeTextError(detail);
    }

    private static string NormalizeTextError(string detail)
    {
        string value = detail.ToLowerInvariant();
        if (value.Contains("unauthorized", StringComparison.Ordinal) || value.Contains("authentication", StringComparison.Ordinal) || value.Contains("token", StringComparison.Ordinal)) return "provider_authentication_failed";
        if (value.Contains("policy", StringComparison.Ordinal) || value.Contains("protected", StringComparison.Ordinal) || value.Contains("forbidden", StringComparison.Ordinal)) return "provider_policy_rejected";
        if (value.Contains("conflict", StringComparison.Ordinal) || value.Contains("already exists", StringComparison.Ordinal)) return "provider_conflict";
        if (value.Contains("not found", StringComparison.Ordinal)) return "provider_not_found";
        return "provider_operation_failed";
    }

    private static string NormalizeKnownCode(string? code) => code switch
    {
        "authentication_unavailable" or "auth_assertion_invalid" or "auth_assertion_expired"
            or "auth_assertion_not_yet_valid" or "auth_audience_mismatch" or "auth_scope_denied"
            or "auth_project_mismatch" or "auth_key_unknown" or "auth_key_revoked" or "auth_replay_detected"
            or "auth_key_provider_unavailable" or "auth_secret_decryption_failed" or "auth_protocol_unsupported"
            or "provider_capability_missing" => code,
        "repository_settings_invalid" or "repository_settings_approval_cancelled" or "repository_settings_write_failed" => code,
        "provider_unavailable" => "provider_unavailable",
        "selected_commit_patch_invalid" or "expected_head_mismatch" or "staged_changes_present" => code,
        "provider_remote_not_found" or "provider_remote_ambiguous" or "provider_remote_mismatch" => code,
        "unauthorized" or "invalid_service_token" or "service_token_expired" or "service_token_scope_missing" => "provider_authentication_failed",
        "policy_rejected" or "protected_branch" or "forbidden" or "repository_not_allowed" => "provider_policy_rejected",
        "retryable" or "rate_limited" or "temporarily_unavailable" => "provider_retryable_failure",
        "conflict" or "already_exists" or "release_already_exists" => "provider_conflict",
        "not_found" or "repository_not_found" or "branch_not_found" or "tag_not_found" or "release_not_found" => "provider_not_found",
        _ => "provider_operation_failed",
    };
}
