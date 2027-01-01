namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Where databases differ, the store behaves the same (ADR 0056).</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => this.factory.Dispose();

    private Task<AgentFlowDbContext> OpenAsync() =>
        this.factory.Services.GetRequiredService<IDbContextFactory<AgentFlowDbContext>>().CreateDbContextAsync(this.token);

    [Fact]
    public async Task Deleting_ReachesWhatHangsOnIt_AndNothingElse()
    {
        var projects = this.factory.Services.GetRequiredService<IProjectStore>();
        Project Filled(string name)
        {
            var project = new Project { Name = name };
            project.Repositories.AddRange([new() { Name = "a", Location = "a" }, new() { Name = "b", Location = "b" }]);
            project.Backlogs.Add(new() { Name = "c", SourceType = BacklogSourceType.Local, Items = { new() { Title = "i", ItemTypeName = "Story" } } });
            project.Backlogs[0].Repositories.AddRange(project.Repositories);
            return project;
        }

        var (one, two) = (Filled("one"), Filled("two"));
        await projects.AddAsync(one, this.token);
        await projects.AddAsync(two, this.token);
        var task = new TaskItem { Title = "t", ProjectId = one.Id, BacklogId = one.Backlogs[0].Id, BacklogItemId = one.Backlogs[0].Items[0].Id };
        await using (var db = await this.OpenAsync())
        {
            task.WorkflowId = (await db.Workflows.FirstAsync(this.token)).Id;
            db.Add(task);
            await db.SaveChangesAsync(this.token);
        }

        (await projects.DeleteRepositoryAsync(one.Id, one.Repositories[0].Id, this.token)).ShouldBeTrue();
        (await projects.GetBacklogAsync(one.Id, one.Backlogs[0].Id, this.token))!.Repositories.Single().Name.ShouldBe("b");
        (await projects.DeleteBacklogAsync(one.Id, one.Backlogs[0].Id, this.token)).ShouldBeTrue();
        (await projects.DeleteAsync(two.Id, this.token)).ShouldBe(ProjectDeleteResult.Deleted);

        await using var after = await this.OpenAsync();
        var kept = await after.Tasks.SingleAsync(t => t.Id == task.Id, this.token);
        (kept.BacklogId, kept.BacklogItemId).ShouldBe((null, null));
        (await after.BacklogItems.CountAsync(this.token)).ShouldBe(0);
        (await after.Set<ProjectRepository>().CountAsync(this.token)).ShouldBe(1);
    }

    [Fact]
    public async Task DeletingAPerson_TakesTheirConversation()
    {
        var user = new User { Subject = "x", UserName = "x" };
        await using var db = await this.OpenAsync();
        var message = new ConversationMessage { UserId = user.Id };
        db.AddRange(user, message);
        await db.SaveChangesAsync(this.token);
        db.Add(new Suggestion { UserId = user.Id, MessageId = message.Id, Tool = "t" });
        await db.SaveChangesAsync(this.token);
        db.ChangeTracker.Clear();

        (await db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync(this.token)).ShouldBe(1);
        (await db.Set<Suggestion>().CountAsync(this.token)).ShouldBe(0);
    }

    /// <summary>"Ab" and "aB" are two people at an OIDC provider; some databases take them for one.</summary>
    [Fact]
    public async Task Text_IsComparedWithCase_AndKeptAsItIs()
    {
        await using var db = await this.OpenAsync();
        db.AddRange(new User { Source = "oidc", Subject = "Ab", UserName = "1" }, new User { Source = "oidc", Subject = "aB", UserName = "Größe 🚀 日本" });
        await db.SaveChangesAsync(this.token);

        (await db.Users.AsNoTracking().SingleAsync(u => u.Source == "oidc" && u.Subject == "aB", this.token)).UserName.ShouldBe("Größe 🚀 日本");
        (await db.Users.AnyAsync(u => u.Source == "oidc" && u.Subject == "ab", this.token)).ShouldBeFalse();
    }

    [Fact]
    public async Task Migrations_MatchTheModel()
    {
        await using var db = await this.OpenAsync();
        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }
}
