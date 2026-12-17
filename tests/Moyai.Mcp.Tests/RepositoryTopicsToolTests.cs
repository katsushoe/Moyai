using System.Reflection;
using ModelContextProtocol.Server;
using Moyai.Cli;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class RepositoryTopicsToolTests
{
    [Theory]
    [InlineData(nameof(MoyaiTools.RepositoryTopicsGet), "repository_topics_get", false)]
    [InlineData(nameof(MoyaiTools.RepositoryTopicsUpdate), "repository_topics_update", true)]
    public void ToolAnnotationsAreExplicit(string method, string name, bool destructive)
    {
        var attribute = typeof(MoyaiTools).GetMethod(method)!.GetCustomAttribute<McpServerToolAttribute>()!;
        Assert.Equal(name, attribute.Name);
        Assert.Equal(destructive, attribute.Destructive);
        Assert.Equal(!destructive, attribute.ReadOnly);
        Assert.True(attribute.OpenWorld);
    }

    [Theory]
    [InlineData("csharp,2d-game", new[] { "csharp", "2d-game" })]
    [InlineData("csharp, 2d-game", new[] { "csharp", "2d-game" })]
    [InlineData("", new string[0])]
    public void CliConvertsTheCommaSeparatedListAndEmptyMeansClear(string value, string[] expected)
    {
        var tool = McpServerTool.Create(typeof(MoyaiTools).GetMethod(nameof(MoyaiTools.RepositoryTopicsUpdate))!, _ => throw new InvalidOperationException("Schema only."));
        var arguments = CliArguments.Convert(CliArguments.Parse(["--project", "Cupper", "--topics", value]), tool.ProtocolTool.InputSchema, "repository_topics_update");
        Assert.Equal("Cupper", arguments["project"]);
        Assert.Equal(expected, Assert.IsType<string[]>(arguments["topics"]));
        // 一覧の指定漏れは全削除として扱わず、送信前に拒否します。
        Assert.Throws<ArgumentException>(() => CliArguments.Convert(CliArguments.Parse(["--project", "Cupper"]), tool.ProtocolTool.InputSchema, "repository_topics_update"));
        Assert.Throws<ArgumentException>(() => CliArguments.Convert(CliArguments.Parse(["--project", "Cupper", "--topics"]), tool.ProtocolTool.InputSchema, "repository_topics_update"));
    }
}
