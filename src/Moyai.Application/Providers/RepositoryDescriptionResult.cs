using System.Text.Json;

namespace Moyai.Application.Providers;

/// <summary>ホスティング側Repositoryの識別情報とDescriptionです。</summary>
public sealed record RepositoryDescriptionState(string Owner, string Name, string? DefaultBranch, string? Description);

/// <summary>秘密値やProviderの生の診断文を含めない型付きエラーです。</summary>
public sealed record RepositoryDescriptionError(string Code, string Outcome, bool Retryable, string SuggestedAction);

/// <summary>Repository Descriptionの取得・更新結果です。Provider応答の共通項目だけを返します。</summary>
public sealed record RepositoryDescriptionResult(bool Ok, string Operation, string Project, string? Provider,
    RepositoryDescriptionState? Repository, RepositoryDescriptionError? Error)
{
    /// <summary>GitHubがRepository Descriptionに許す最大文字数です。</summary>
    public const int MaxLength = 350;

    /// <summary>更新値を検証します。空文字列は削除を意味し、改行などの制御文字は拒否します。</summary>
    public static bool IsValidDescription(string? description) => description is not null && description.Length <= MaxLength
        && !description.Any(char.IsControl);

    /// <summary>未実行と結果不明を区別した失敗を作ります。</summary>
    public static RepositoryDescriptionResult Failure(string project, string? provider, RepositoryOperation operation, string code, bool unknown = false) =>
        new(false, operation.ContractName(), project, provider, null, new(code, unknown ? "unknown" : "not_executed", false,
            unknown ? "check_status" : code == "provider_capability_missing" ? "use_supported_provider" : "inspect_configuration"));

    /// <summary>Provider応答を型付きに投影し、更新では要求値が反映されたことを確認します。</summary>
    public static RepositoryDescriptionResult Parse(string project, string provider, RepositoryOperation operation, RepositoryProviderResult result,
        string? requested = null)
    {
        bool update = operation == RepositoryOperation.DescriptionUpdate;
        if (!result.Ok || result.ResultUnknown)
            return Failure(project, provider, operation, SafeCode(result.ErrorCode) ?? "provider_operation_failed", result.ResultUnknown);
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.Output ?? "null");
            JsonElement root = document.RootElement;
            if (root.GetProperty("ok").ValueKind != JsonValueKind.True) throw new JsonException();
            if (root.TryGetProperty("error", out JsonElement error) && error.ValueKind != JsonValueKind.Null) throw new JsonException();
            JsonElement data = root.GetProperty("data");
            string owner = RequiredString(data, "owner");
            string name = RequiredString(data, "repo");
            string? defaultBranch = OptionalString(data, "default_branch");
            JsonElement value = data.GetProperty("description");
            string? description = value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => value.GetString(),
                _ => throw new JsonException(),
            };
            // 削除はGitHubがnullまたは空文字列で返すため、どちらも同じ結果として扱います。
            if (update && (description ?? "") != (requested ?? "")) throw new JsonException();
            return new(true, operation.ContractName(), project, provider, new(owner, name, defaultBranch, description), null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        { return Failure(project, provider, operation, "provider_invalid_response", update); }
    }

    private static string RequiredString(JsonElement data, string property)
    {
        JsonElement value = data.GetProperty(property);
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()! : throw new JsonException();
    }

    private static string? OptionalString(JsonElement data, string property) =>
        !data.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
            : value.ValueKind == JsonValueKind.String ? value.GetString() : throw new JsonException();

    private static string? SafeCode(string? code) => code is { Length: > 0 and <= 100 }
        && code.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_') ? code : null;
}
