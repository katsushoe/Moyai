using System.ComponentModel;
using System.IO.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Moyai.Application.Releases;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class ToolErrorFilterProtocolTests
{
    [Fact]
    public async Task ClientReceivesReasonForExpectedToolErrorsOnly()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorFilter.Create))
            .WithTools<ThrowingTools>();
        await using ServiceProvider provider = services.BuildServiceProvider();
        McpServer server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task running = server.RunAsync(stop.Token);

        await using (McpClient client = await McpClient.CreateAsync(new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()), cancellationToken: stop.Token))
        {
            CallToolResult invalid = await client.CallToolAsync("invalid_input", cancellationToken: stop.Token);
            CallToolResult notFound = await client.CallToolAsync("not_found", cancellationToken: stop.Token);
            CallToolResult unexpected = await client.CallToolAsync("unexpected", cancellationToken: stop.Token);

            Assert.True(invalid.IsError);
            Assert.Contains("invalid_argument: Use a literal branch name.", Text(invalid), StringComparison.Ordinal);
            // SDKは「An error occurred invoking '<tool>': 」を前置きするため、理由が含まれることを確認します。
            Assert.True(notFound.IsError);
            Assert.EndsWith("release_not_found: Release '0.9.1' was not found.", Text(notFound), StringComparison.Ordinal);
            Assert.True(unexpected.IsError);
            Assert.DoesNotContain("internal detail", Text(unexpected), StringComparison.Ordinal);
        }

        await stop.CancelAsync();
        try { await running; } catch (OperationCanceledException) { }
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    [McpServerToolType]
    private sealed class ThrowingTools
    {
        [McpServerTool(Name = "invalid_input"), Description("Throws an input error.")]
        public static string InvalidInput() => throw new ArgumentException("Use a literal branch name.", "source");

        [McpServerTool(Name = "not_found"), Description("Throws a Moyai business error.")]
        public static string NotFound() => throw new ReleaseNotFoundException("0.9.1");

        [McpServerTool(Name = "unexpected"), Description("Throws an unexpected error.")]
        public static string Unexpected() => throw new InvalidOperationException("internal detail");
    }
}
