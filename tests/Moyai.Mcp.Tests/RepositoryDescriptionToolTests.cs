using System.Reflection;
using ModelContextProtocol.Server;
using Moyai.Cli;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class RepositoryDescriptionToolTests
{
    [Theory]
    [InlineData(nameof(MoyaiTools.RepositoryDescriptionGet), "repository_description_get", false)]
    [InlineData(nameof(MoyaiTools.RepositoryDescriptionUpdate), "repository_description_update", true)]
    public void ToolAnnotationsAreExplicit(string method, string name, bool destructive)
    {
        var attribute = typeof(MoyaiTools).GetMethod(method)!.GetCustomAttribute<McpServerToolAttribute>()!;
        Assert.Equal(name, attribute.Name);
        Assert.Equal(destructive, attribute.Destructive);
        Assert.Equal(!destructive, attribute.ReadOnly);
        Assert.True(attribute.OpenWorld);
    }

    [Theory]
    [InlineData("New text")]
    [InlineData("")]
    public void CliPassesTheDescriptionUnchanged(string description)
    {
        var tool = McpServerTool.Create(typeof(MoyaiTools).GetMethod(nameof(MoyaiTools.RepositoryDescriptionUpdate))!, _ => throw new InvalidOperationException("Schema only."));
        var arguments = CliArguments.Convert(CliArguments.Parse(["--project", "Cupper", "--description", description]), tool.ProtocolTool.InputSchema, "repository_description_update");
        Assert.Equal("Cupper", arguments["project"]);
        Assert.Equal(description, arguments["description"]);
        Assert.Throws<ArgumentException>(() => CliArguments.Convert(CliArguments.Parse(["--project", "Cupper"]), tool.ProtocolTool.InputSchema, "repository_description_update"));
    }
}
