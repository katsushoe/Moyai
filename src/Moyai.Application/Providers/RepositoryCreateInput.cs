namespace Moyai.Application.Providers;

/// <summary>Provider上へ新しいRepositoryを作る入力です。存在確認・重複・権限はProviderが判断します。</summary>
public sealed record RepositoryCreateInput(string RepositoryId, string Owner, string Name, string? Visibility = null,
    string? Description = null, string? LocalRoot = null, string? DevelopBranch = null, string? MainBranch = null)
{
    /// <summary>入力形式だけを検証します。</summary>
    public void Validate()
    {
        // GithubieのRepository ID形式（^[A-Za-z][A-Za-z0-9]*$、128文字以下）に合わせ、送信前に止めます。
        if (string.IsNullOrEmpty(RepositoryId) || RepositoryId.Length > 128 || !char.IsAsciiLetter(RepositoryId[0])
            || !RepositoryId.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("RepositoryId must start with an ASCII letter and contain only ASCII letters and digits (maximum 128 characters).", nameof(RepositoryId));
        RequireIdentifier(Owner, nameof(Owner), 39, allowDot: false);
        RequireIdentifier(Name, nameof(Name), 100, allowDot: true);
        if (Name is "." or ".." || Name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Name must not be '.', '..' or end with '.git'.", nameof(Name));
        if (Visibility is not (null or "private" or "public"))
            throw new ArgumentException("Visibility must be private or public.", nameof(Visibility));
        if (Description is not null && (Description.Length > 350 || Description.Any(char.IsControl)))
            throw new ArgumentException("Description must be at most 350 characters without control characters.", nameof(Description));
        if (LocalRoot is not null && (string.IsNullOrWhiteSpace(LocalRoot) || !Path.IsPathFullyQualified(LocalRoot) || LocalRoot.Any(char.IsControl)))
            throw new ArgumentException("Local root must be an absolute path.", nameof(LocalRoot));
        RequireBranch(DevelopBranch, nameof(DevelopBranch));
        RequireBranch(MainBranch, nameof(MainBranch));
    }

    /// <summary>作成後にProjectへ記録するRemote URLです。</summary>
    public string RepositoryUrl => $"https://github.com/{Owner}/{Name}.git";

    private static void RequireIdentifier(string? value, string parameterName, int maximum, bool allowDot)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maximum || !char.IsAsciiLetterOrDigit(value[0])
            || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-') && !(allowDot && character == '.')))
            throw new ArgumentException($"{parameterName} must start with an ASCII letter or digit and contain only ASCII letters, digits, hyphens, underscores{(allowDot ? " or dots" : "")} (maximum {maximum} characters).", parameterName);
    }

    private static void RequireBranch(string? value, string parameterName)
    {
        if (value is null) return;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 255 || value.StartsWith('-') || value.StartsWith('/') || value.EndsWith('/')
            || value.EndsWith('.') || value.Contains("..", StringComparison.Ordinal) || value.Contains("@{", StringComparison.Ordinal)
            || value.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || value.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character) || "~^:?*[\\".Contains(character, StringComparison.Ordinal)))
            throw new ArgumentException($"{parameterName} must be a literal branch name.", parameterName);
    }
}
