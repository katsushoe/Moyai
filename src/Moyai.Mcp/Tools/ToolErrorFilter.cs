using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Moyai.Mcp.Tools;

/// <summary>Tool呼び出しの想定内エラーを、理由付きのMCPエラーとしてクライアントへ返します。</summary>
/// <remarks>
/// SDKはMcpException以外の例外を汎用メッセージへ置き換えるため、入力不備（ArgumentException）と
/// Moyaiが定義した業務例外だけを「code: message」形式のMcpExceptionへ変換します。それ以外の例外は変換しません。
/// </remarks>
public static class ToolErrorFilter
{
    /// <summary>CallTool要求のフィルターです。</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Create(McpRequestHandler<CallToolRequestParams, CallToolResult> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return async (request, cancellationToken) =>
        {
            try { return await next(request, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (IsExpected(exception)) { throw ToMcpException(exception); }
        };
    }

    /// <summary>クライアントへ理由を返す想定内エラーかどうかを判定します。</summary>
    public static bool IsExpected(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is McpException or OperationCanceledException) return false;
        return exception is ArgumentException
            || (exception is InvalidOperationException && exception.GetType().Assembly.GetName().Name?.StartsWith("Moyai.", StringComparison.Ordinal) == true);
    }

    /// <summary>例外を「code: message」形式のMcpExceptionへ変換します。</summary>
    public static McpException ToMcpException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new McpException($"{Code(exception)}: {exception.Message}", exception);
    }

    private static string Code(Exception exception)
    {
        if (exception is Moyai.Application.Providers.ProviderRoutingException routing) return routing.Code;
        string name = exception is ArgumentException ? "InvalidArgument" : exception.GetType().Name;
        if (name.EndsWith("Exception", StringComparison.Ordinal)) name = name[..^"Exception".Length];
        var builder = new StringBuilder(name.Length + 8);
        for (int index = 0; index < name.Length; index++)
        {
            char current = name[index];
            if (char.IsUpper(current) && index > 0) builder.Append('_');
            builder.Append(char.ToLowerInvariant(current));
        }
        return builder.ToString();
    }
}
