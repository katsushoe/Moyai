using System.ComponentModel;
using ModelContextProtocol.Server;
using Moyai.Application.Authentication;

namespace Moyai.Mcp.Tools;

/// <summary>公開鍵情報の参照だけをMCPと動的CLIへ提供します。鍵の変更はCLI専用です（ADR 0028）。</summary>
[McpServerToolType]
public sealed class AssertionTools(IAssertionAdministration administration)
{
    [McpServerTool(Name = "assertion_key_get", ReadOnly = true), Description("Returns current public JWK, issuer, validity and signing-key state for trust distribution. Never returns private material.")]
    public Task<AssertionTrustKey?> Get(string kid, CancellationToken cancellationToken = default) => administration.GetAsync(kid, cancellationToken);
}
