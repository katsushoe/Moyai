namespace Moyai.Application.Providers;

/// <summary>衝突した1ファイルの明示的な解消方法です。Contentはchoice=contentの場合だけ指定します。</summary>
public sealed record RepositoryMergeResolution(string Path, string Choice, string? Content = null);

/// <summary>現在のローカルbranchへの取り込みを、推測なしで指定する入力です。</summary>
public sealed record RepositoryMergeInput(string Branch, string ExpectedHead, string SourceKind, string Source,
    string ExpectedSourceSha, string FastForward, string? Message = null, IReadOnlyList<RepositoryMergeResolution>? Resolutions = null)
{
    /// <summary>入力形式だけを検証します。参照の実在、保護branch、衝突の有無はProviderが判断します。</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(Source);
        RequireSha(ExpectedHead, nameof(ExpectedHead));
        RequireSha(ExpectedSourceSha, nameof(ExpectedSourceSha));
        if (Branch.Any(char.IsControl) || Source.Any(char.IsControl)) throw new ArgumentException("Branch and source must not contain control characters.");
        if (SourceKind is not ("branch" or "remote_branch" or "tag" or "commit"))
            throw new ArgumentException("Source kind must be branch, remote_branch, tag or commit.", nameof(SourceKind));
        if (SourceKind == "commit") RequireSha(Source, nameof(Source));
        if (FastForward is not ("allow" or "never" or "only"))
            throw new ArgumentException("Fast-forward must be allow, never or only.", nameof(FastForward));
        if (Message is not null && (string.IsNullOrWhiteSpace(Message) || Message.Length > 4096 || Message.Contains('\0')))
            throw new ArgumentException("Merge message must be omitted or contain 1 to 4096 characters.", nameof(Message));

        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (RepositoryMergeResolution? resolution in Resolutions ?? [])
        {
            if (resolution is null || string.IsNullOrEmpty(resolution.Path) || !paths.Add(resolution.Path))
                throw new ArgumentException("Each resolution needs a unique path.", nameof(Resolutions));
            bool valid = resolution.Choice is "current" or "source" ? resolution.Content is null
                : resolution.Choice == "content" && resolution.Content is not null;
            if (!valid) throw new ArgumentException("A resolution needs choice current or source without content, or choice content with the full text.", nameof(Resolutions));
        }
    }

    private static void RequireSha(string? value, string name)
    {
        if (value is null || value.Length != 40 || !value.All(Uri.IsHexDigit))
            throw new ArgumentException("A full 40-character hexadecimal SHA is required.", name);
    }
}
