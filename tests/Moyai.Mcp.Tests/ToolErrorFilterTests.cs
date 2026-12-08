using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Moyai.Application.Providers;
using Moyai.Application.Releases;
using Moyai.Domain.Releases;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class ToolErrorFilterTests
{
    [Fact]
    public async Task InvalidArgumentIsReturnedWithReason()
    {
        McpException exception = await Assert.ThrowsAsync<McpException>(() => Invoke(new ArgumentException("Use a literal branch name.", "source")));

        Assert.StartsWith("invalid_argument: Use a literal branch name.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MoyaiBusinessErrorsKeepTheirCode()
    {
        McpException notFound = await Assert.ThrowsAsync<McpException>(() => Invoke(new ReleaseNotFoundException("0.9.1")));
        McpException transition = await Assert.ThrowsAsync<McpException>(() => Invoke(new InvalidReleaseTransitionException(ReleaseStatus.Draft, ReleaseStatus.Withdrawn)));
        McpException routing = await Assert.ThrowsAsync<McpException>(() => Invoke(new ProviderRoutingException("provider_capability_missing", "Not supported.")));

        Assert.Equal("release_not_found: Release '0.9.1' was not found.", notFound.Message);
        Assert.StartsWith("invalid_release_transition: ", transition.Message, StringComparison.Ordinal);
        Assert.Equal("provider_capability_missing: Not supported.", routing.Message);
    }

    [Fact]
    public async Task UnexpectedErrorsAreNotExposed()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Invoke(new InvalidOperationException("internal detail")));
        await Assert.ThrowsAsync<IOException>(() => Invoke(new IOException("C:\\secret\\path")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Invoke(new OperationCanceledException()));
    }

    [Fact]
    public async Task SuccessfulResultPassesThrough()
    {
        var expected = new CallToolResult();
        McpRequestHandler<CallToolRequestParams, CallToolResult> handler = ToolErrorFilter.Create((_, _) => ValueTask.FromResult(expected));

        Assert.Same(expected, await handler(null!, CancellationToken.None));
    }

    private static async Task Invoke(Exception exception)
    {
        McpRequestHandler<CallToolRequestParams, CallToolResult> handler = ToolErrorFilter.Create((_, _) => throw exception);
        await handler(null!, CancellationToken.None);
    }
}
