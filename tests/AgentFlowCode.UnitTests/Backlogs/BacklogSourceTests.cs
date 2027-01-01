namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the backlog-source abstraction: local backlogs read their items
/// from the store; Jira, GitHub and GitLab are "not connected yet" stubs.
/// </summary>
public sealed class BacklogSourceTests
{
    private readonly InMemoryBacklogItemStore store = new();
    private readonly BacklogSourceFactory factory;

    public BacklogSourceTests() => this.factory = new BacklogSourceFactory(this.store);

    [Fact]
    public async Task LocalBacklog_ReturnsStoredItemsAsConnected()
    {
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.Local };
        var item = new BacklogItem { BacklogId = backlog.Id, Title = "First item" };
        this.store.Items.Add(item);

        var result = await this.factory.Create(BacklogSourceType.Local).GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        result.Items.ShouldHaveSingleItem().Title.ShouldBe("First item");
    }

    [Theory]
    [InlineData(BacklogSourceType.Jira)]
    [InlineData(BacklogSourceType.GitHub)]
    [InlineData(BacklogSourceType.GitLab)]
    public void RemoteBacklogs_ThrowNotConnectedYet(BacklogSourceType sourceType)
    {
        var backlog = new ProjectBacklog { Name = "b", SourceType = sourceType, BaseUrl = "https://example.com" };

        var exception = Should.Throw<ConnectorNotConnectedException>(
            () => this.factory.Create(sourceType).GetItemsAsync(backlog).GetAwaiter().GetResult());
        exception.Message.ShouldContain("not connected");
    }

    /// <summary>Minimal item store for the source tests.</summary>
    private sealed class InMemoryBacklogItemStore : IBacklogItemStore
    {
        public List<BacklogItem> Items { get; } = [];

        public Task<IReadOnlyList<BacklogItem>> ListAsync(Guid backlogId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BacklogItem>>(this.Items.Where(i => i.BacklogId == backlogId).ToList());

        public Task<BacklogItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(this.Items.FirstOrDefault(i => i.Id == itemId));

        public Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default)
        {
            this.Items.Add(item);
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default)
        {
            this.Items.RemoveAll(i => i.Id == itemId);
            return Task.FromResult(true);
        }
    }
}
