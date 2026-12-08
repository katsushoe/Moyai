using Microsoft.Data.Sqlite;
using Moyai.Application.Projects;
using Moyai.Application.Releases;
using Moyai.Domain.Events;
using Moyai.Domain.Releases;
using Moyai.Infrastructure.Persistence;

namespace Moyai.Infrastructure.Tests.Persistence;

public sealed class ReleaseDeleteDraftTests
{
    [Fact]
    public async Task DeleteDraftHidesDraftAndRecordsEvent()
    {
        await using var fixture = new Fixture();
        ReleaseService service = await fixture.CreateAsync();
        Release draft = await service.CreateAsync(new CreateReleaseCommand("Moyai", "0.9.1", ReleaseChannel.Stable, null, "agent", "test"));

        Release deleted = await service.DeleteDraftAsync(new DeleteDraftReleaseCommand("Moyai", "0.9.1", draft.Revision, "agent", "test"));

        Assert.NotNull(deleted.DeletedAt);
        await Assert.ThrowsAsync<ReleaseNotFoundException>(() => service.GetAsync("Moyai", "0.9.1"));
        Assert.Empty(await service.ListAsync("Moyai"));
        Release stored = await service.GetAsync("Moyai", "0.9.1", includeDeleted: true);
        Assert.Equal(ReleaseStatus.Draft, stored.Status);
        Assert.Equal(deleted.Revision, stored.Revision);
        Assert.Equal(1L, await fixture.ScalarAsync("SELECT COUNT(*) FROM events WHERE entity_type='release' AND event_type='release_deleted';"));
    }

    [Fact]
    public async Task DeleteDraftRejectsNonDraftAndKeepsRelease()
    {
        await using var fixture = new Fixture();
        ReleaseService service = await fixture.CreateAsync();
        Release draft = await service.CreateAsync(new CreateReleaseCommand("Moyai", "1.0.0", ReleaseChannel.Stable, null, "agent", "test"));
        Release planned = await service.TransitionAsync(new TransitionReleaseCommand("Moyai", "1.0.0", ReleaseStatus.Planned, draft.Revision, "agent", "test"));

        await Assert.ThrowsAsync<ReleaseNotDeletableException>(() => service.DeleteDraftAsync(new DeleteDraftReleaseCommand("Moyai", "1.0.0", planned.Revision, "agent", "test")));

        Release stored = await service.GetAsync("Moyai", "1.0.0");
        Assert.Null(stored.DeletedAt);
        Assert.Equal(planned.Revision, stored.Revision);
    }

    [Fact]
    public async Task DeleteDraftWithStaleRevisionKeepsRelease()
    {
        await using var fixture = new Fixture();
        ReleaseService service = await fixture.CreateAsync();
        await service.CreateAsync(new CreateReleaseCommand("Moyai", "1.0.0", ReleaseChannel.Stable, null, "agent", "test"));

        await Assert.ThrowsAsync<RevisionConflictException>(() => service.DeleteDraftAsync(new DeleteDraftReleaseCommand("Moyai", "1.0.0", 99, "agent", "test")));

        Assert.Null((await service.GetAsync("Moyai", "1.0.0")).DeletedAt);
        Assert.Equal(0L, await fixture.ScalarAsync("SELECT COUNT(*) FROM events WHERE event_type='release_deleted';"));
    }

    [Fact]
    public async Task DeleteDraftWithStaleReadKeepsChangedRelease()
    {
        await using var fixture = new Fixture();
        ReleaseService service = await fixture.CreateAsync();
        Release draft = await service.CreateAsync(new CreateReleaseCommand("Moyai", "1.0.0", ReleaseChannel.Stable, null, "agent", "test"));
        Release planned = await service.TransitionAsync(new TransitionReleaseCommand("Moyai", "1.0.0", ReleaseStatus.Planned, draft.Revision, "agent", "test"));
        ReleaseService staleReader = fixture.CreateWith(new StaleReadRepository(fixture.Releases, draft));

        await Assert.ThrowsAsync<RevisionConflictException>(() => staleReader.DeleteDraftAsync(new DeleteDraftReleaseCommand("Moyai", "1.0.0", planned.Revision, "agent", "test")));

        Release stored = await service.GetAsync("Moyai", "1.0.0");
        Assert.Equal(ReleaseStatus.Planned, stored.Status);
        Assert.Null(stored.DeletedAt);
    }

    private sealed class StaleReadRepository(IReleaseRepository inner, Release stale) : IReleaseRepository
    {
        public Task AddAsync(Release release, ProjectEvent projectEvent, CancellationToken cancellationToken = default) => inner.AddAsync(release, projectEvent, cancellationToken);
        public Task<Release?> GetAsync(Guid projectId, string version, bool includeDeleted = false, CancellationToken cancellationToken = default) => Task.FromResult<Release?>(stale);
        public Task<IReadOnlyList<Release>> ListAsync(Guid projectId, bool includeDeleted = false, CancellationToken cancellationToken = default) => inner.ListAsync(projectId, includeDeleted, cancellationToken);
        public Task UpdateAsync(Release release, long expectedRevision, ProjectEvent projectEvent, CancellationToken cancellationToken = default) => inner.UpdateAsync(release, expectedRevision, projectEvent, cancellationToken);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"moyai-release-delete-{Guid.NewGuid():N}.db");
        private SqliteProjectRepository? _projects;
        private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString();

        public async Task<ReleaseService> CreateAsync()
        {
            var options = new SqliteDatabaseOptions(ConnectionString);
            await new SqliteDatabaseInitializer(options).InitializeAsync();
            var projects = new SqliteProjectRepository(options);
            _projects = projects;
            Releases = new SqliteReleaseRepository(options);
            await new ProjectService(projects, TimeProvider.System).CreateAsync(new CreateProjectCommand("Moyai", "source", "install", "https://github.com/example/moyai", null, "dotnet", "local", "agent", "test"));
            return CreateWith(Releases);
        }

        public SqliteReleaseRepository Releases { get; private set; } = null!;

        public ReleaseService CreateWith(IReleaseRepository releases) => new(_projects!, releases, TimeProvider.System);

        public async Task<long> ScalarAsync(string sql)
        {
            await using var connection = new SqliteConnection(ConnectionString);
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            return (long)(await command.ExecuteScalarAsync() ?? 0L);
        }

        public ValueTask DisposeAsync()
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
            return ValueTask.CompletedTask;
        }
    }
}
