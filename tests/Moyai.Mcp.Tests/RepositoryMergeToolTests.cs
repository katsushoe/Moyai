using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Server;
using Moyai.Cli;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class RepositoryMergeToolTests
{
    private static readonly MethodInfo Method = typeof(MoyaiTools).GetMethod(nameof(MoyaiTools.RepositoryMerge))!;
    private static readonly JsonElement Schema = McpServerTool.Create(Method, _ => throw new InvalidOperationException("Schema-only test.")).ProtocolTool.InputSchema;
    private static readonly string[] Required = ["--project", "Display", "--branch", "develop", "--expected-head", new('a', 40), "--source-kind", "remote_branch",
        "--source", "origin/main", "--expected-source-sha", new('b', 40), "--fast-forward", "never"];

    [Fact]
    public void ToolIsDestructiveAndRequiresEveryExplicitInput()
    {
        var attribute = Method.GetCustomAttribute<McpServerToolAttribute>()!;
        Assert.Equal("repository_merge", attribute.Name);
        Assert.True(attribute.Destructive);
        Assert.Equal(["project", "branch", "expectedHead", "sourceKind", "source", "expectedSourceSha", "fastForward"],
            Schema.GetProperty("required").EnumerateArray().Select(static item => item.GetString()!));
        Assert.Throws<ArgumentException>(() => CliArguments.Convert(CliArguments.Parse(Required[..^2]), Schema, "repository_merge"));
    }

    [Fact]
    public void CliParsesResolutionsAsJsonArray()
    {
        var values = CliArguments.Convert(CliArguments.Parse([.. Required, "--resolutions", """[{"path":"a,b.md","choice":"content","content":"x, y"}]"""]), Schema, "repository_merge");
        JsonElement resolutions = Assert.IsType<JsonElement>(values["resolutions"]);
        Assert.Equal("a,b.md", resolutions[0].GetProperty("path").GetString());
        Assert.Equal("x, y", resolutions[0].GetProperty("content").GetString());
        Assert.Throws<ArgumentException>(() => CliArguments.Convert(CliArguments.Parse([.. Required, "--resolutions", "{}"]), Schema, "repository_merge"));
    }
}
