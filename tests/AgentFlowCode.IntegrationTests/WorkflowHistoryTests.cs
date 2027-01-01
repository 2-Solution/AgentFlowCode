namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>History of a workflow over the real API (issue #37, ADR 0041).</summary>
public sealed class WorkflowHistoryTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task EveryChange_IsKeptWithItsPerson_AndCanComeBack()
    {
        var (client, workflow) = await this.StartAsync();
        var saved = await this.SaveAsync(client, workflow, workflow.Yaml + "\n# changed");
        saved.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await this.SaveAsync(client, workflow with { Revision = 2 }, workflow.Yaml + "\n# changed")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = await client.PostAsync($"/api/workflows/{workflow.Id}/revisions/1/restore", null, this.token);

        (await restored.Content.ReadFromJsonAsync<WorkflowDetailDto>(this.token))!.Yaml.ShouldBe(workflow.Yaml);
        var history = (await client.GetFromJsonAsync<List<WorkflowRevisionDto>>($"/api/workflows/{workflow.Id}/revisions", this.token))!;
        history.Select(r => (r.Number, r.ChangedBy, r.RestoredFrom)).ShouldBe([(3, "Tess Tester", 1), (2, "Tess Tester", null), (1, null, null)]);
        (await client.GetFromJsonAsync<WorkflowRevisionDto>($"/api/workflows/{workflow.Id}/revisions/2", this.token))!.Yaml!.ShouldEndWith("# changed");
    }

    [Fact]
    public async Task ChangeBasedOnAnOldState_OverwritesNothing()
    {
        var (client, workflow) = await this.StartAsync();
        await this.SaveAsync(client, workflow, workflow.Yaml + "\n# first");

        var late = await this.SaveAsync(client, workflow, workflow.Yaml + "\n# late");

        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await client.GetFromJsonAsync<WorkflowDetailDto>($"/api/workflows/{workflow.Id}", this.token))!.Yaml.ShouldEndWith("# first");
    }

    [Fact]
    public async Task WorkflowOlderThanTheHistory_KeepsItsFirstState()
    {
        var (client, workflow) = await this.StartAsync();
        await using (var db = await this.factory.Services.GetRequiredService<IDbContextFactory<AgentFlowDbContext>>().CreateDbContextAsync(this.token))
        {
            await db.WorkflowRevisions.ExecuteDeleteAsync(this.token);
            await db.Workflows.ExecuteUpdateAsync(set => set.SetProperty(w => w.Revision, 0), this.token);
        }

        (await client.GetFromJsonAsync<List<WorkflowRevisionDto>>($"/api/workflows/{workflow.Id}/revisions", this.token))!.ShouldHaveSingleItem();
        await this.SaveAsync(client, workflow with { Revision = 0 }, workflow.Yaml + "\n# changed");

        (await client.GetFromJsonAsync<WorkflowRevisionDto>($"/api/workflows/{workflow.Id}/revisions/1", this.token))!.Yaml.ShouldBe(workflow.Yaml);
    }

    private async Task<(HttpClient Client, WorkflowDetailDto Workflow)> StartAsync()
    {
        var client = this.factory.CreateClient();
        var id = (await client.GetFromJsonAsync<List<WorkflowSummaryDto>>("/api/workflows", this.token))![0].Id;
        return (client, (await client.GetFromJsonAsync<WorkflowDetailDto>($"/api/workflows/{id}", this.token))!);
    }

    private Task<HttpResponseMessage> SaveAsync(HttpClient client, WorkflowDetailDto workflow, string yaml) => client.PutAsJsonAsync(
        $"/api/workflows/{workflow.Id}?basedOn={workflow.Revision}", new SaveWorkflowRequest(workflow.Name, workflow.Description, workflow.Version, yaml), this.token);
}
