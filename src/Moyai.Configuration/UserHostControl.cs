using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace Moyai.Configuration;

/// <summary>現在ユーザー専用パイプへ送る制御要求です。Optionsは管理コマンドのCLIオプション（先頭の--を除く）です。</summary>
public sealed record HostControlRequest(string Command, IReadOnlyDictionary<string, string?>? Options = null);

/// <summary>制御要求への応答です。管理コマンドの成功結果はResult、失敗理由はErrorとMessageに入ります。</summary>
public sealed record HostControlResponse(bool Ok, string Status, int ProcessId, string ServerUrl, string? Error = null,
    HostConfigurationState? Configuration = null, DateTimeOffset? HostStartedAtUtc = null, JsonElement? Result = null, string? Message = null);

public static class UserHostControl
{
    /// <summary>MCPへ公開せず、現在ユーザーのCLIから制御パイプ経由でのみ実行する鍵・Token管理コマンドです（ADR 0028）。</summary>
    public static IReadOnlySet<string> AdministrationCommands { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "token-issue", "token-rotate", "token-revoke",
        "assertion-key-prepare", "assertion-key-activate", "assertion-key-revoke",
        "assertion-protector-rotate", "assertion-secret-rewrap",
    };

    public static string PipeName
    {
        get
        {
            string identity = OperatingSystem.IsWindows()
                ? WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Current Windows SID is unavailable.")
                : Environment.UserName;
            return "moyai-host-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)))[..24];
        }
    }

    public static Task<HostControlResponse?> SendAsync(string command, TimeSpan timeout, CancellationToken cancellationToken = default)
        => SendAsync(command, timeout, null, cancellationToken);

    public static Task<HostControlResponse?> SendAsync(string command, TimeSpan timeout, string? pipeName, CancellationToken cancellationToken = default)
        => SendAsync(new HostControlRequest(command), timeout, pipeName, null, cancellationToken);

    /// <summary>制御要求を送り、応答を返します。ホストへ接続できない場合はnullです。responseTimeoutの既定は10秒です。</summary>
    public static async Task<HostControlResponse?> SendAsync(HostControlRequest controlRequest, TimeSpan timeout, string? pipeName,
        TimeSpan? responseTimeout = null, CancellationToken cancellationToken = default)
    {
        string request = JsonSerializer.Serialize(controlRequest);
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var pipe = new NamedPipeClientStream(".", pipeName ?? PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        connection.CancelAfter(timeout);
        try
        {
            await pipe.ConnectAsync(connection.Token);
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        using var responseCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        responseCancellation.CancelAfter(responseTimeout ?? TimeSpan.FromSeconds(10));
        using var reader = new StreamReader(pipe, leaveOpen: true);
        try
        {
            // ACK後にStreamWriterを破棄すると、終了済みサーバーへの再flushが発生し得ます。
            await pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(request + "\n"), responseCancellation.Token);
            string? response = await reader.ReadLineAsync(responseCancellation.Token);
            HostControlResponse result = response is null ? throw new IOException("Moyai host disconnected before returning its control response.")
                : JsonSerializer.Deserialize<HostControlResponse>(response) ?? throw new IOException("Moyai host returned an empty control response.");
            await pipe.WriteAsync("ack\n"u8.ToArray(), responseCancellation.Token);
            return result;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Moyai host connected but did not complete its control response within {(responseTimeout ?? TimeSpan.FromSeconds(10)).TotalSeconds:0} seconds. Check host state before repeating the command."), exception);
        }
    }
}
