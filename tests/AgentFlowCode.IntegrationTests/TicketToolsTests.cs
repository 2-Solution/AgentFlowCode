namespace AgentFlowCode.IntegrationTests;

using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>An agent reads the ticket of its run and comments on it, and gets no further (issue #82, ADR 0067).</summary>
public sealed class TicketToolsTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly ITracker tracker = Substitute.For<ITracker>();
    private readonly IServiceProvider services;
    private readonly HttpClient api;

    public TicketToolsTests()
    {
        var trackers = Substitute.For<ITrackers>();
        trackers.For(Arg.Any<ProjectBacklog>()).Returns(this.tracker);
        trackers.ForReading(Arg.Any<ProjectBacklog>()).Returns(this.tracker);
        var app = this.factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(trackers)));
        (this.api, this.services) = (app.CreateClient(), app.Services);
    }

    public void Dispose()
    {
        this.api.Dispose();
        this.factory.Dispose();
    }

    [Fact]
    public async Task AnAgent_ReachesItsTicketAndThoseLinkedWithIt_NothingElse()
    {
        this.tracker.ReadAsync(Key("7"), Arg.Any<CancellationToken>()).Returns(new Ticket("#7", "Login", "Issue", "open", "As in #9.", [], [new TicketLink(TicketLinkKind.BlockedBy, "#8", "Base")]));
        this.tracker.ReadAsync(Key("9"), Arg.Any<CancellationToken>()).Returns(new Ticket("#9", "Old login", "Issue", "closed", "See #10.", [], []));
        var tools = await this.ToolsAsync(mayComment: false);

        (await tools.ListAsync(this.token)).Select(t => t.Name).ShouldBe(["read_ticket", "read_ticket_comments"]);
        (await tools.CallAsync("read_ticket", [], this.token)).Text.ShouldContain("#8");
        (await tools.CallAsync("read_ticket", new() { ["key"] = "9" }, this.token)).Text.ShouldContain("Old login"); // Named in the text.
        var refused = await tools.CallAsync("read_ticket", new() { ["key"] = "#10" }, this.token); // Only the linked one names it.

        refused.Succeeded.ShouldBeFalse();
        refused.Text.ShouldContain("#7, #8, #9");
        await this.tracker.DidNotReceive().ReadAsync(Key("10"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AComment_CallsNobody_AndHasALimit()
    {
        this.tracker.ReadAsync(Key("7"), Arg.Any<CancellationToken>()).Returns(new Ticket("#7", "Login", "Issue", "open", "", [], []));
        var tools = await this.ToolsAsync(mayComment: true);

        (await tools.CallAsync("comment_ticket", new() { ["text"] = "Done, @mia" }, this.token)).Succeeded.ShouldBeTrue();
        await this.tracker.Received(1).CommentAsync(Key("7"), Arg.Is<string>(t => t.Contains("Done") && !t.Contains("@mia")), Arg.Any<CancellationToken>());
        (await tools.CallAsync("comment_ticket", new() { ["text"] = " " }, this.token)).Succeeded.ShouldBeFalse();
        for (var i = 0; i < 9; i++)
        {
            (await tools.CallAsync("comment_ticket", new() { ["text"] = "more" }, this.token)).Succeeded.ShouldBeTrue();
        }

        (await tools.CallAsync("comment_ticket", new() { ["text"] = "more" }, this.token)).Text.ShouldContain("its 10 comments");
    }

    /// <summary>With and without the sign, as people and agents write it.</summary>
    private static string Key(string number) => Arg.Is<string>(k => k.TrimStart('#') == number);

    private async Task<TicketTools> ToolsAsync(bool mayComment)
    {
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var made = await this.PostAsync<ProjectBacklogDto>($"/api/projects/{project.Id}/backlogs", new SaveBacklogRequest("b", "local", null, null, null, []));
        var itemId = (await this.PostAsync<BacklogItemDto>($"/api/projects/{project.Id}/backlogs/{made.Id}/items", new CreateBacklogItemRequest("Login", null))).Id;
        var backlogs = this.services.GetRequiredService<BacklogServices>();
        var backlog = (await backlogs.Projects.GetBacklogAsync(project.Id, made.Id, this.token))!;
        (backlog.SourceType, backlog.WritesBack, backlog.ProjectKey) = (BacklogSourceType.GitHub, true, "o/r");
        var item = (await backlogs.Items.GetAsync(itemId, this.token))!;
        item.ExternalId = "#7";
        return new TicketTools(backlog, item, backlogs, new BacklogActor(AgentTool.Comment, "build", Guid.NewGuid(), [item.Id]), true, mayComment);
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        var response = await this.api.PostAsJsonAsync(path, body, this.token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(this.token))!;
    }
}
