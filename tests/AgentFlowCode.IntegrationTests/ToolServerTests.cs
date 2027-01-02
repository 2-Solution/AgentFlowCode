namespace AgentFlowCode.IntegrationTests;

using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Shouldly;
using Xunit;

/// <summary>A tool server set up as a connection, with a real server of the protocol behind it (issue #49, ADR 0067).</summary>
public sealed class ToolServerTests : IAsyncLifetime
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private WebApplication server = null!;
    private HttpClient admin = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddMcpServer().WithHttpTransport().WithTools<Shelf>();
        this.server = builder.Build();
        this.server.Use((context, next) =>
        {
            if (context.Request.Headers.Authorization == "Bearer shelf-secret")
            {
                return next(context);
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        });
        this.server.MapMcp("/mcp");
        await this.server.StartAsync(this.token);
        this.admin = this.factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        await this.server.DisposeAsync();
        this.factory.Dispose();
    }

    private string Address => this.server.Urls.First() + "/mcp";

    [Fact]
    public async Task OnlyAcceptedTools_AreOffered_ToTheProjectsOfTheServer()
    {
        var shop = await this.IdAsync("/api/projects", new CreateProjectRequest("Shop", string.Empty, null, null));
        var request = new SaveConnectionRequest("Shelf", "Mcp", this.Address, "token", null, "shelf-secret", false, [shop]);
        var id = await this.IdAsync("/api/connections", request);
        var servers = this.factory.Services.GetRequiredService<IToolServers>();

        var offered = await this.admin.GetFromJsonAsync<List<OfferedToolDto>>($"/api/connections/{id}/tools", this.token);
        offered!.Select(t => (t.Name, t.Changes)).ShouldBe([("find", false), ("drop", true)], ignoreOrder: true);
        (await this.admin.GetFromJsonAsync<StageStateDto>($"/api/connections/{id}/state", this.token))!.Details.ShouldBe("answers, offers 2 tools");
        (await Should.ThrowAsync<InvalidOperationException>(() => servers.OpenAsync(shop, "Shelf", true, this.token))).Message.ShouldContain("no tool of the server 'Shelf' is accepted");

        (await this.admin.PutAsJsonAsync($"/api/connections/{id}", request with { Token = null, ReadTools = ["find"], ChangeTools = ["find"] }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.admin.PutAsJsonAsync($"/api/connections/{id}", request with { Token = null, ReadTools = ["find"], ChangeTools = ["drop"] }, this.token)).EnsureSuccessStatusCode();
        (await this.admin.PutAsJsonAsync($"/api/connections/{id}", request with { Token = null }, this.token)).EnsureSuccessStatusCode(); // Without a word about them they stay.

        var reading = await servers.OpenAsync(shop, "shelf", false, this.token);
        await using (reading as IAsyncDisposable)
        {
            (await reading.ListAsync(this.token)).Select(t => t.Name).ShouldBe(["shelf_find"]);
            (await reading.CallAsync("shelf_find", new() { ["word"] = "tea" }, this.token)).ShouldBe(new StepToolResult(true, "tea: shelf 3"));
        }

        var changing = await servers.OpenAsync(shop, "Shelf", true, this.token);
        await using (changing as IAsyncDisposable)
        {
            (await changing.ListAsync(this.token)).Count.ShouldBe(2);
            (await changing.CallAsync("shelf_drop", [], this.token)).Succeeded.ShouldBeFalse();
        }

        (await Should.ThrowAsync<InvalidOperationException>(() => servers.OpenAsync(Guid.NewGuid(), "Shelf", false, this.token))).Message.ShouldContain("for this project");
    }

    [Fact]
    public async Task AWrongToken_IsSaid_WithoutShowingIt()
    {
        var id = await this.IdAsync("/api/connections", new SaveConnectionRequest("Shelf", "Mcp", this.Address, "token", null, "old-secret", true, null));

        var response = await this.admin.GetAsync($"/api/connections/{id}/tools", this.token);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var said = await response.Content.ReadAsStringAsync(this.token);
        said.ShouldContain("refuses the token");
        said.ShouldNotContain("old-secret");
    }

    private async Task<Guid> IdAsync(string path, object request)
    {
        var response = await this.admin.PostAsJsonAsync(path, request, this.token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(this.token)).GetProperty("id").GetGuid();
    }

    [McpServerToolType]
    private sealed class Shelf
    {
        [McpServerTool(Name = "find", ReadOnly = true), Description("Finds a thing.")]
        public static string Find(string word) => $"{word}: shelf 3";

        [McpServerTool(Name = "drop"), Description("Throws it away.")]
        public static string Drop() => throw new InvalidOperationException("not today");
    }
}
