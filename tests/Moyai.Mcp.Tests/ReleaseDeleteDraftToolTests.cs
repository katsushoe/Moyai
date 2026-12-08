using System.Reflection;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Moyai.Application.Projects;
using Moyai.Application.Releases;
using Moyai.Domain.Releases;
using Moyai.Infrastructure.Persistence;
using Moyai.Mcp.Tools;

namespace Moyai.Mcp.Tests;

public sealed class ReleaseDeleteDraftToolTests
{
    [Fact]
    public async Task DeleteDraftToolDeletesDraftAndReportsRejectionsAsMcpErrors()
    {
        string root = Path.Combine(Path.GetTempPath(), "moyai-delete-draft-tool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var options = new SqliteDatabaseOptions(new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "test.db"), Pooling = false }.ToString());
        try
        {
            await new SqliteDatabaseInitializer(options).InitializeAsync();
            var projectRepository = new SqliteProjectRepository(options);
            var projects = new ProjectService(projectRepository, TimeProvider.System);
            await projects.CreateAsync(new CreateProjectCommand("Yosuga"));
            var releases = new ReleaseService(projectRepository, new SqliteReleaseRepository(options), TimeProvider.System);
            var tools = new MoyaiTools(projects, null!, null!, null!, releases, null!, null!, null!, null!, null!, null!, null!);
            McpServerToolAttribute attribute = typeof(MoyaiTools).GetMethod(nameof(MoyaiTools.ReleaseDeleteDraft))!.GetCustomAttribute<McpServerToolAttribute>()!;
            Assert.Equal("release_delete_draft", attribute.Name);
            Assert.True(attribute.Destructive);

            Release draft = await releases.CreateAsync(new CreateReleaseCommand("Yosuga", "0.9.1", ReleaseChannel.Stable, null, "agent", "test"));
            Release deleted = await tools.ReleaseDeleteDraft("Yosuga", "0.9.1", draft.Revision, "agent", "test");
            Assert.NotNull(deleted.DeletedAt);

            Release other = await releases.CreateAsync(new CreateReleaseCommand("Yosuga", "1.0.0", ReleaseChannel.Stable, null, "agent", "test"));
            Release planned = await releases.TransitionAsync(new TransitionReleaseCommand("Yosuga", "1.0.0", ReleaseStatus.Planned, other.Revision, "agent", "test"));
            McpException notDraft = await Assert.ThrowsAsync<McpException>(() => tools.ReleaseDeleteDraft("Yosuga", "1.0.0", planned.Revision, "agent", "test"));
            Assert.Contains("'Planned'", notDraft.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<McpException>(() => tools.ReleaseDeleteDraft("Yosuga", "1.0.0", 99, "agent", "test"));
            McpException alreadyDeleted = await Assert.ThrowsAsync<McpException>(() => tools.ReleaseDeleteDraft("Yosuga", "0.9.1", deleted.Revision, "agent", "test"));
            Assert.Contains("not found", alreadyDeleted.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<McpException>(() => tools.ReleaseDeleteDraft("Missing", "0.9.1", 1, "agent", "test"));
        }
        finally { Directory.Delete(root, true); }
    }
}
