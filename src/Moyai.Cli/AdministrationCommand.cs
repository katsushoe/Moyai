using System.Text.Json;
using Moyai.Configuration;

namespace Moyai.Cli;

/// <summary>
/// 鍵・Token管理コマンドを、MCPではなく現在ユーザー専用の制御パイプでホストへ送ります（ADR 0028）。
/// </summary>
internal static class AdministrationCommand
{
    /// <summary>鍵の再暗号化などは時間がかかるため、状態確認用の10秒より長く、ホスト側の上限（2分）より少し長く待ちます。</summary>
    internal static readonly TimeSpan AdministrationResponseTimeout = TimeSpan.FromSeconds(150);

    /// <summary>成功時は結果JSONを標準出力へ、失敗時は構造化エラーを標準エラーへ書き、終了コードを返します。</summary>
    internal static async Task<int> ExecuteAsync(string command, Dictionary<string, string?> options, TextWriter output, TextWriter error,
        string? pipeName = null, CancellationToken cancellationToken = default)
    {
        HostControlResponse? response;
        try
        {
            response = await UserHostControl.SendAsync(new HostControlRequest(command, options),
                TimeSpan.FromSeconds(2), pipeName, AdministrationResponseTimeout, cancellationToken);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException)
        {
            return Fail(command, "result_unknown", "The host accepted the command but its result was lost. Check the key or token state before repeating it. " + exception.Message, error);
        }
        if (response is null)
            return Fail(command, "host_not_running", "The Moyai host is not running for the current user. Start it with 'moyaictl host start'.", error);
        if (!response.Ok || response.Result is not { } result)
            return Fail(command, response.Error ?? "administration_failed", response.Message ?? "The host returned no result.", error);
        await output.WriteLineAsync(result.GetRawText());
        return 0;
    }

    private static int Fail(string command, string code, string message, TextWriter error)
    {
        error.WriteLine(JsonSerializer.Serialize(new { command, ok = false, fatal = false, summary = message, error = new { code, message } }));
        return 1;
    }
}
