namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using AgentFlowCode.Api;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Hints;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>The AI speaks up by itself, by the rules of the person, and what both know (ADR 0069, 0070).</summary>
public sealed class HelpTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory root = new();
    private readonly WebApplicationFactory<AgentFlowCode.Api.Program> factory;
    private readonly ScriptedModel model = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient person;

    public HelpTests()
    {
        _ = this.root.CreateClient(); // Creates the administrator both hosts know.
        this.factory = this.root.WithWebHostBuilder(b => b.UseSetting("Hints:Minutes", "0.0001").ConfigureTestServices(s => s.AddSingleton<IAssistantModel>(this.model)));
        this.person = this.factory.CreateClient();
        this.person.DefaultRequestHeaders.Authorization = this.root.CreateClient().DefaultRequestHeaders.Authorization;
    }

    public void Dispose()
    {
        this.factory.Dispose();
        this.root.Dispose();
    }

    [Fact]
    public async Task AFactThatMatters_BecomesAHint_AndAYesSolvesIt()
    {
        var (project, backlog) = await this.BacklogWithoutWorkflowAsync();
        var workflow = (await this.person.GetFromJsonAsync<List<WorkflowSummaryDto>>("/api/workflows", this.token))![0].Id;
        this.model.Steps.Enqueue(messages =>
        {
            messages[1].Text.ShouldContain($"[no-workflow:{backlog}]");
            messages[1].Text.ShouldContain("2. Tell me when something I set up cannot work yet");
            return Call("hint", new
            {
                fact = $"no-workflow:{backlog}", rule = 2, weight = "Risk", text = "Tickets of Ideas start nothing.",
                action = "use_workflow", arguments = new { projectId = project, workflowId = workflow },
            });
        });
        this.model.Steps.Enqueue(_ => Say("Done."));

        var hint = (await this.LookAsync()).ShouldHaveSingleItem();

        hint.Weight.ShouldBe("Important", "the system decides what may interrupt");
        hint.Page.ShouldBe($"/projects/{project}/settings/backlogs");
        hint.Rule.ShouldStartWith("Tell me when something I set up");
        hint.Effect[0].ShouldBe(new EffectLine("Project", "Garden"));
        (await this.person.PostAsync($"/api/help/hints/{hint.Id}/accept", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.person.PostAsync($"/api/help/hints/{hint.Id}/accept", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await this.person.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{project}", this.token))!.DefaultWorkflowId.ShouldBe(workflow);
        (await this.HelpAsync()).Rules[1].Yes.ShouldBe(1);
    }

    [Fact]
    public async Task ANo_IsNotAskedAgain_AndAFactIsJudgedOnce()
    {
        var (_, backlog) = await this.BacklogWithoutWorkflowAsync();
        this.model.Steps.Enqueue(_ => Call("hint", new { fact = $"no-workflow:{backlog}", rule = 2, weight = "Small", text = "No workflow." }));
        this.model.Steps.Enqueue(_ => Say("Done."));
        var hint = (await this.LookAsync()).ShouldHaveSingleItem();
        (await this.person.PostAsync($"/api/help/hints/{hint.Id}/decline", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // The model has nothing left to say: asking it again would fail.
        (await this.LookAsync()).ShouldBeEmpty();
        (await this.LookAsync()).ShouldBeEmpty();
        var help = await this.HelpAsync();
        (help.Problem, help.Rules[1].No, this.model.Seen.Count).ShouldBe((null, 1, 2));
        help.Seen.ShouldContain(s => s.StartsWith($"no-workflow:{backlog}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhoWantsNoHints_GetsNone_AndNoModelIsAsked()
    {
        await this.BacklogWithoutWorkflowAsync();
        (await this.person.PutAsJsonAsync("/api/help", new SaveHelpRequest(false), this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await this.person.GetFromJsonAsync<HintsResponse>("/api/help/hints", this.token))!.Hints.ShouldBeEmpty();
        await Task.Delay(300, this.token);

        this.model.Seen.ShouldBeEmpty();
    }

    [Fact]
    public async Task OfAResult_OnlyAFactMayCome_AndAnInventedFactOrRule_IsRefused()
    {
        var (_, backlog) = await this.BacklogWithoutWorkflowAsync();
        this.model.Steps.Enqueue(_ => Call("hint", new { fact = "made-up", rule = 1, weight = "Small", text = "x" }));
        this.model.Steps.Enqueue(messages =>
        {
            Results(messages).ShouldContain("name a fact from the list");
            return Call("hint", new { fact = $"no-workflow:{backlog}", rule = 2, weight = "Small", text = "x", action = "list_projects" });
        });
        this.model.Steps.Enqueue(messages =>
        {
            Results(messages).ShouldContain("no such action");
            return Call("hint", new { fact = $"no-workflow:{backlog}", rule = 2, weight = "Small", text = "x", action = "delete_project", arguments = new { projectId = Guid.NewGuid() } });
        });
        this.model.Steps.Enqueue(messages =>
        {
            Results(messages).ShouldContain("does not exist");
            return Say("Nothing then.");
        });

        (await this.LookAsync()).ShouldBeEmpty();
        this.model.Failure.ShouldBeNull();
    }

    [Fact]
    public async Task ARule_BelongsToOnePerson_AndCanBeTakenBack()
    {
        var rule = (await this.HelpAsync()).Rules[0];
        (await this.person.PutAsJsonAsync($"/api/help/rules/{rule.Id}", new SaveHelpRuleRequest("Warn me only about production.", null), this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var changed = (await this.HelpAsync()).Rules[0];
        (changed.Text, changed.Before, changed.IsOn).ShouldBe(("Warn me only about production.", rule.Text, true));
        (await this.person.PutAsJsonAsync($"/api/help/rules/{rule.Id}", new SaveHelpRuleRequest(changed.Before, false), this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.HelpAsync()).Rules[0].ShouldBe(rule with { Before = "Warn me only about production.", IsOn = false });

        foreach (var one in (await this.HelpAsync()).Rules)
        {
            (await this.person.DeleteAsync($"/api/help/rules/{one.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await this.HelpAsync()).Rules.ShouldBeEmpty("who removes them does not get them back");
        (await this.person.PostAsJsonAsync("/api/help/rules", new SaveHelpRuleRequest("password: hunter2000", null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AFact_IsRecordedAfterAYes_AndTheConversationKnowsIt()
    {
        var (project, _) = await this.BacklogWithoutWorkflowAsync();
        this.model.Steps.Enqueue(_ => Call("remember", new { text = "The tests need a database.", projectId = project, source = "said in the conversation" }));
        this.model.Steps.Enqueue(_ => Say("I would record it."));
        var suggestion = (await this.SayAsync("Our tests need a database", $"/projects/{project}")).Messages[^1].Suggestions.ShouldHaveSingleItem();
        (await this.FactsAsync(project)).ShouldBeEmpty();
        (await this.person.PostAsync($"/api/assistant/suggestions/{suggestion.Id}/accept", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var fact = (await this.FactsAsync(project)).ShouldHaveSingleItem();
        (fact.Text, fact.Source).ShouldBe(("The tests need a database.", "said in the conversation"));
        (await this.FactsAsync(null)).ShouldBeEmpty();

        this.model.Steps.Enqueue(messages =>
        {
            messages[0].Text.ShouldContain("- this project: The tests need a database.");
            return Say("Yes.");
        });
        await this.SayAsync("Do you know?", $"/projects/{project}/backlog");

        (await this.person.PostAsJsonAsync("/api/facts", new SaveFactRequest("The token is ghp_abcdefghijklmnopqrstuvwxyz0123", null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.person.DeleteAsync($"/api/facts/{fact.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.FactsAsync(project)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ADevice_IsAskedNowAndThen_AndAStageOnItMovesWithIt()
    {
        var (project, _) = await this.BacklogWithoutWorkflowAsync();
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        var port = ((IPEndPoint)door.LocalEndpoint).Port;
        var device = (await (await this.person.PostAsJsonAsync("/api/devices", new SaveDeviceRequest("Nook", "Server", $"http://127.0.0.1:{port}", "ssh from the office", null), this.token)).Content.ReadFromJsonAsync<DeviceDto>(this.token))!;
        var stage = new StageDto(Guid.Empty, "Test", 1, "Test", "Address", null, null, null, null, "/shop", "/shop/health", null, false, [], false, DeviceId: device.Id);
        (await (await this.person.PostAsJsonAsync($"/api/projects/{project}/stages", stage, this.token)).Content.ReadFromJsonAsync<StageDto>(this.token))!.Address.ShouldBe($"http://127.0.0.1:{port}/shop");
        (await this.person.DeleteAsync($"/api/devices/{device.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await this.factory.Services.GetRequiredService<ReachClock>().LookAsync(this.token);
        (await this.DevicesAsync()).Single().LastReached.ShouldNotBeNull();
        door.Stop();
        await this.factory.Services.GetRequiredService<ReachClock>().LookAsync(this.token);
        (await this.DevicesAsync()).Single().MissingSince.ShouldNotBeNull();

        (await this.person.PutAsJsonAsync($"/api/devices/{device.Id}", new SaveDeviceRequest("Nook", "Server", "https://nook.example.org", null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var moved = (await this.person.GetFromJsonAsync<StagesResponse>($"/api/projects/{project}/stages", this.token))!.Stages.Single();
        (moved.Address, moved.HealthAddress).ShouldBe(("https://nook.example.org/shop", "https://nook.example.org/shop/health"));
        (await this.person.PutAsJsonAsync($"/api/devices/{device.Id}", new SaveDeviceRequest("Nook", "Server", null, null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void WhatWasDecided_StaysQuiet_UntilItIsOver()
    {
        var now = DateTimeOffset.UtcNow;
        Hint Of(HintState state, int daysAgo = 0) => new() { Signal = "a", State = state, DecidedAt = now.AddDays(-daysAgo) };
        IReadOnlyList<Signal> found = [new("a", "x", "/")];

        HintService.New(found, [Of(HintState.Open)], now).ShouldBeEmpty();
        HintService.New(found, [Of(HintState.No, 400)], now).ShouldBeEmpty();
        HintService.New(found, [Of(HintState.Yes, 2)], now).ShouldBeEmpty();
        HintService.New(found, [Of(HintState.Yes, 40)], now).Count.ShouldBe(1);
        HintService.New(found, [Of(HintState.Over)], now).Count.ShouldBe(1);
    }

    /// <summary>Lets the AI look, and waits until it is through.</summary>
    private async Task<IReadOnlyList<HintDto>> LookAsync()
    {
        var before = (await this.HelpAsync()).LookedAt;
        await this.person.GetFromJsonAsync<HintsResponse>("/api/help/hints", this.token);
        for (var i = 0; i < 200 && (await this.HelpAsync()).LookedAt == before; i++)
        {
            await Task.Delay(50, this.token);
        }

        this.model.Failure.ShouldBeNull();
        (await this.HelpAsync()).LookedAt.ShouldNotBe(before);
        await using var scope = this.factory.Services.CreateAsyncScope();
        var user = (await scope.ServiceProvider.GetRequiredService<Application.Users.IUserStore>().ListAsync(this.token))[0];
        return [.. (await scope.ServiceProvider.GetRequiredService<IHelpStore>().ListHintsAsync(user.Id, this.token)).Where(h => h.State == HintState.Open)
            .Select(h => new HintDto(h.Id, h.Page, h.Weight.ToString(), h.Text, h.RuleId, h.Rule, h.Tool, JsonSerializer.Deserialize<List<EffectLine>>(h.EffectJson, JsonSerializerOptions.Web)!, h.State.ToString(), h.Problem))];
    }

    private async Task<(Guid Project, Guid Backlog)> BacklogWithoutWorkflowAsync()
    {
        (await this.person.PostAsJsonAsync("/api/inference-systems", new SaveInferenceSystemRequest("Models", "openai-compatible", "http://localhost/v1", "m", [], null, null, true), this.token)).IsSuccessStatusCode.ShouldBeTrue();
        await this.person.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Garden", "", null, null), this.token);
        var project = (await this.person.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", this.token))!.Single().Id;
        var backlog = (await (await this.person.PostAsJsonAsync($"/api/projects/{project}/backlogs", new SaveBacklogRequest("Ideas", "Local", null, null, null, null), this.token)).Content.ReadFromJsonAsync<ProjectBacklogDto>(this.token))!;
        return (project, backlog.Id);
    }

    private async Task<HelpDto> HelpAsync() => (await this.person.GetFromJsonAsync<HelpDto>("/api/help", this.token))!;

    private async Task<List<FactDto>> FactsAsync(Guid? project) => (await this.person.GetFromJsonAsync<List<FactDto>>("/api/facts" + (project is null ? "" : $"?projectId={project}"), this.token))!;

    private async Task<List<DeviceDto>> DevicesAsync() => (await this.person.GetFromJsonAsync<List<DeviceDto>>("/api/devices", this.token))!;

    private async Task<ConversationDto> SayAsync(string text, string page)
    {
        (await this.person.PostAsJsonAsync("/api/assistant/messages", new SayRequest(text, page), this.token)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        for (var i = 0; i < 200; i++)
        {
            if ((await this.person.GetFromJsonAsync<ConversationDto>("/api/assistant", this.token))! is { IsThinking: false } talk)
            {
                this.model.Failure.ShouldBeNull();
                return talk;
            }

            await Task.Delay(50, this.token);
        }

        throw new TimeoutException("The answer did not end.");
    }

    private static ChatResponse Say(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private static ChatResponse Call(string tool, object arguments) => new(new ChatMessage(ChatRole.Assistant,
        [new FunctionCallContent(Guid.NewGuid().ToString(), tool, JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value))]));

    private static string Results(IEnumerable<ChatMessage> messages) =>
        string.Concat(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.Result?.ToString()));
}
