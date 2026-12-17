using System.Text.Json;

namespace Moyai.Application.Providers;

/// <summary>ホスティング側Repositoryの識別情報とTopicsです。</summary>
public sealed record RepositoryTopicsState(string Owner, string Name, string[] Topics);

/// <summary>Repository Topicsの取得・置き換え結果です。Provider応答の共通項目だけを返します。</summary>
public sealed record RepositoryTopicsResult(bool Ok, string Operation, string Project, string? Provider,
    RepositoryTopicsState? Repository, RepositoryDescriptionError? Error)
{
    /// <summary>GitHubが1リポジトリに許すTopicの最大件数です。</summary>
    public const int MaxTopics = 20;

    /// <summary>GitHubが1つのTopicに許す最大文字数です。</summary>
    public const int MaxLength = 50;

    /// <summary>
    /// 置き換え後の一覧を検証します。空配列は全削除です。各Topicは英小文字・数字・ハイフンで先頭は英小文字か数字、
    /// 50文字以下、最大20件で重複を含めません（Githubieの検査と同じ規則です）。
    /// </summary>
    public static bool IsValidTopics(IReadOnlyList<string?>? topics)
    {
        if (topics is null || topics.Count > MaxTopics) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? topic in topics)
        {
            if (string.IsNullOrEmpty(topic) || topic.Length > MaxLength || !IsLowerAlphanumeric(topic[0])
                || !topic.All(static character => IsLowerAlphanumeric(character) || character == '-') || !seen.Add(topic)) return false;
        }
        return true;
    }

    /// <summary>未実行と結果不明を区別した失敗を作ります。</summary>
    public static RepositoryTopicsResult Failure(string project, string? provider, RepositoryOperation operation, string code, bool unknown = false) =>
        new(false, operation.ContractName(), project, provider, null, RepositoryDescriptionResult.Failure(project, provider, operation, code, unknown).Error);

    /// <summary>Provider応答を型付きに投影し、置き換えでは要求した一覧と同じ集合になったことを確認します。</summary>
    public static RepositoryTopicsResult Parse(string project, string provider, RepositoryOperation operation, RepositoryProviderResult result,
        IReadOnlyList<string>? requested = null)
    {
        bool update = operation == RepositoryOperation.TopicsUpdate;
        if (!result.Ok || result.ResultUnknown)
        {
            RepositoryDescriptionError error = RepositoryDescriptionResult.Parse(project, provider, operation, result).Error!;
            return new(false, operation.ContractName(), project, provider, null, error);
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.Output ?? "null");
            JsonElement root = document.RootElement;
            if (root.GetProperty("ok").ValueKind != JsonValueKind.True) throw new JsonException();
            if (root.TryGetProperty("error", out JsonElement error) && error.ValueKind != JsonValueKind.Null) throw new JsonException();
            JsonElement data = root.GetProperty("data");
            string owner = RequiredString(data, "owner");
            string name = RequiredString(data, "repo");
            JsonElement values = data.GetProperty("topics");
            if (values.ValueKind != JsonValueKind.Array) throw new JsonException();
            string[] topics = values.EnumerateArray()
                .Select(static value => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new JsonException()).ToArray();
            // GitHubは並び順を保証しないため、置き換えの確認は集合として比べます。
            if (update && !new HashSet<string>(topics, StringComparer.Ordinal).SetEquals(requested ?? [])) throw new JsonException();
            return new(true, operation.ContractName(), project, provider, new(owner, name, topics), null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        { return Failure(project, provider, operation, "provider_invalid_response", update); }
    }

    private static string RequiredString(JsonElement data, string property)
    {
        JsonElement value = data.GetProperty(property);
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()! : throw new JsonException();
    }

    private static bool IsLowerAlphanumeric(char character) => character is >= 'a' and <= 'z' or >= '0' and <= '9';
}
