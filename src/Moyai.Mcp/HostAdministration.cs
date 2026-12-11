using System.Globalization;
using Moyai.Application.Authentication;

namespace Moyai.Mcp;

/// <summary>
/// 鍵・Token管理コマンドを実行します。MCP Toolとしては公開せず、現在ユーザー専用の制御パイプからのみ呼び出します（ADR 0028）。
/// </summary>
public sealed class HostAdministration(IAssertionAdministration assertions, ServiceTokenLifecycleService tokens)
{
    /// <summary>コマンドとCLIオプションをすべて検証してから、対応する管理操作を実行します。</summary>
    public async Task<object> ExecuteAsync(string command, IReadOnlyDictionary<string, string?> options, CancellationToken cancellationToken)
    {
        var reader = new OptionReader(options);
        Func<Task<object>> operation = command switch
        {
            "token-issue" or "token-rotate" => Token(reader, command == "token-rotate", cancellationToken),
            "token-revoke" => Revoke(reader, cancellationToken),
            "assertion-key-prepare" => async () => await assertions.PrepareAsync(cancellationToken).ConfigureAwait(false),
            "assertion-key-activate" => Activate(reader, cancellationToken),
            "assertion-key-revoke" => RevokeKey(reader.Required("kid"), cancellationToken),
            "assertion-protector-rotate" => async () => new { key_version = await assertions.RotateProtectorAsync(cancellationToken).ConfigureAwait(false) },
            "assertion-secret-rewrap" => async () => new { count = await assertions.RewrapAsync(cancellationToken).ConfigureAwait(false) },
            _ => throw new ArgumentException($"Unknown administration command '{command}'."),
        };
        reader.EnsureConsumed();
        return await operation().ConfigureAwait(false);
    }

    private Func<Task<object>> Token(OptionReader reader, bool rotate, CancellationToken cancellationToken)
    {
        string audience = reader.Required("audience");
        string[] scopes = reader.List("scopes");
        DateTimeOffset? expiresAt = reader.Time("expires-at");
        string actorType = reader.Required("actor-type");
        string actorName = reader.Required("actor-name");
        return async () => rotate
            ? await tokens.RotateAsync(audience, scopes, expiresAt, actorType, actorName, cancellationToken).ConfigureAwait(false)
            : await tokens.IssueAsync(audience, scopes, expiresAt, actorType, actorName, cancellationToken).ConfigureAwait(false);
    }

    private Func<Task<object>> Revoke(OptionReader reader, CancellationToken cancellationToken)
    {
        string audience = reader.Required("audience");
        string actorType = reader.Required("actor-type");
        string actorName = reader.Required("actor-name");
        return async () => await tokens.RevokeAsync(audience, actorType, actorName, cancellationToken).ConfigureAwait(false);
    }

    private Func<Task<object>> Activate(OptionReader reader, CancellationToken cancellationToken)
    {
        string kid = reader.Required("kid");
        bool confirmed = reader.Flag("trust-distribution-confirmed");
        int overlap = reader.Integer("overlap-seconds") ?? 86400;
        return async () =>
        {
            await assertions.ActivateAsync(kid, overlap, confirmed, cancellationToken).ConfigureAwait(false);
            return new { ok = true, key_id = kid };
        };
    }

    private Func<Task<object>> RevokeKey(string kid, CancellationToken cancellationToken) => async () =>
    {
        await assertions.RevokeAsync(kid, cancellationToken).ConfigureAwait(false);
        return new { ok = true, key_id = kid };
    };

    /// <summary>未知のオプションを実行前に拒否するため、読み取ったオプションを記録します。</summary>
    private sealed class OptionReader(IReadOnlyDictionary<string, string?> options)
    {
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);

        public string Required(string name) =>
            Optional(name) is { Length: > 0 } value ? value : throw new ArgumentException($"--{name} is required.");

        public string[] List(string name) =>
            Required(name).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        public DateTimeOffset? Time(string name) => Optional(name) is { } value
            ? DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : null;

        public int? Integer(string name) => Optional(name) is { } value
            ? int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture) : null;

        /// <summary>値のない指定はtrue、未指定はfalseです。</summary>
        public bool Flag(string name)
        {
            _used.Add(name);
            if (!options.TryGetValue(name, out string? value)) return false;
            return value is null || bool.Parse(value);
        }

        public void EnsureConsumed()
        {
            string? unknown = options.Keys.FirstOrDefault(key => !_used.Contains(key));
            if (unknown is not null) throw new ArgumentException($"Unknown option --{unknown}.");
        }

        private string? Optional(string name)
        {
            _used.Add(name);
            if (!options.TryGetValue(name, out string? value)) return null;
            return value ?? throw new ArgumentException($"--{name} requires a value.");
        }
    }
}
