namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>The start page and the picture of the resources (ADR 0051).</summary>
public sealed class StartAndResourcesTests : IDisposable
{
    private const string Project = "00000000-0000-0000-0000-000000000003";
    private const string Backlog = "00000000-0000-0000-0000-000000000005";
    private const string TaskId = "00000000-0000-0000-0000-000000000007";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public StartAndResourcesTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.JSInterop.Setup<string>("agentFlowBrowser").SetResult("Mozilla/5.0 (iPhone) Mobile");
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.backend.Answers["GET api/auth/me"] = """{"id":"00000000-0000-0000-0000-000000000001","userName":"mia","displayName":"Mia Berger","source":"local","isAdmin":false,"isDisabled":false,"isLocked":false}""";
        this.backend.Answers["GET api/projects"] = $$"""[{"id":"{{Project}}","name":"Shop","description":"","repositoryCount":1,"backlogCount":1,"createdAt":"2027-01-01T10:00:00Z"}]""";
        this.backend.Answers["GET api/projects/" + Project] = $$"""
            {"id":"{{Project}}","name":"Shop","description":"","createdAt":"2027-01-01T10:00:00Z",
             "repositories":[{"id":"00000000-0000-0000-0000-000000000004","name":"shop","sourceType":"LocalGit","location":"/srv/shop"}],
             "backlogs":[{"id":"{{Backlog}}","name":"Ideas","sourceType":"Local","repositoryIds":[]}]}
            """;
        this.backend.Answers["GET api/tasks"] = "[]";
    }

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void Start_LeadsThroughTheOpenQuestions_AndSendsTheAnswer()
    {
        this.backend.Answers["GET api/tasks"] = $$"""[{"id":"{{TaskId}}","title":"Cart","description":"","createdAt":"2027-01-01T10:00:00Z","run":{"state":"WaitingForUser","step":"Architect","since":"2027-01-01T10:00:00Z"} }]""";
        this.backend.Answers[$"GET api/tasks/{TaskId}/runs/latest"] = $$"""
            {"id":"00000000-0000-0000-0000-000000000008","taskId":"{{TaskId}}","state":"WaitingForUser","startedAt":"2027-01-01T10:00:00Z","events":[],"nodes":[],
             "graph":{"workflowId":"w","title":"W","description":"","triggerKind":"","edges":[],"mermaid":"","nodes":[{"id":"a","title":"Architect","role":"architect","agentName":"","harness":"","hasQuestion":true,"state":"WaitingForUser"}]},
             "questions":[
              {"id":"00000000-0000-0000-0000-00000000000b","nodeId":"a","prompt":"Second?","choices":[],"mode":"Ask","askedAt":"2027-01-01T10:02:00Z","autoAnswered":false},
              {"id":"00000000-0000-0000-0000-00000000000a","nodeId":"a","prompt":"First?","choices":["Yes","No"],"mode":"Ask","askedAt":"2027-01-01T10:01:00Z","autoAnswered":false}]}
            """;
        this.backend.Answers[$"POST api/tasks/{TaskId}/runs/00000000-0000-0000-0000-000000000008/questions/00000000-0000-0000-0000-00000000000a/answer"] = "{}";

        var cut = this.context.Render<Start>();

        cut.Find("h1").TextContent.ShouldBe("What shall we build, Mia?");
        cut.Find(".talk-steps").TextContent.ShouldContain("1 of 2");
        cut.Find(".talk-question h2").TextContent.ShouldBe("First?");
        cut.FindAll(".talk-choice")[0].Click();
        this.backend.Sent.ShouldContain(s => s.Contains("/answer") && s.Contains("\"Yes\"", StringComparison.Ordinal));

        cut.FindAll(".talk-steps button")[1].Click();
        cut.Find(".talk-question h2").TextContent.ShouldBe("Second?");
        cut.FindAll(".talk-own input").ShouldHaveSingleItem();
    }

    [Fact]
    public void Start_TakesTheTicketBack_WhenNoWorkflowFits()
    {
        const string Item = "00000000-0000-0000-0000-000000000009";
        this.backend.Answers[$"POST api/projects/{Project}/backlogs/{Backlog}/items"] = $$"""{"id":"{{Item}}","itemTypeName":"Story","title":"x","createdAt":"2027-01-01T10:00:00Z"}""";
        this.backend.Answers["POST api/tasks"] = "400 {\"errors\":[\"No workflow is wired.\"]}";
        this.backend.Answers[$"DELETE api/projects/{Project}/backlogs/{Backlog}/items/{Item}"] = "{}";
        var cut = this.context.Render<Start>();

        cut.Find(".talk-compose textarea").Input("Guests can order");
        cut.Find(".talk-compose").Submit();

        cut.Find(".chat .validation-errors").TextContent.ShouldContain("No workflow is wired.");
        cut.Find(".talk-compose textarea").GetAttribute("value").ShouldBe("Guests can order");
        this.backend.Sent.ShouldContain(s => s.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public void Resources_ShowWhatIsSetUp_AndTheDeviceInFrontOfThePerson()
    {
        this.backend.Answers["GET api/inference-systems"] = """[{"id":"00000000-0000-0000-0000-000000000002","name":"Models","type":"openai-compatible","baseUrl":"http://10.0.0.5/v1","defaultModel":"qwen","models":[],"isDefault":true}]""";
        this.backend.Answers["GET api/agents"] = """[{"harness":"claude","problem":null,"signedInBy":"subscription"},{"harness":"codex","problem":null,"signedInBy":null}]""";
        this.backend.Answers[$"GET api/projects/{Project}/stages"] = """{"stages":[],"records":[],"approvers":[],"mayChange":false}""";

        var cut = this.context.Render<Resources>();

        cut.FindAll(".net-name").Select(d => d.TextContent).ShouldBe(["You", "Models", "Claude Code"]); // Nobody set up Codex.
        cut.FindAll(".side").ShouldBeEmpty(); // Details only when asked for.
        cut.FindAll(".net-node").Last().Click();
        cut.Find(".side h2").TextContent.ShouldBe("Claude Code");
        cut.Find(".net-host-head").Click();
        cut.Find(".side").TextContent.ShouldContain("/srv/shop");
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("models", true)]
    [InlineData("nas.local", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("172.40.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("fd00::1", true)]
    [InlineData("api.example.com", false)]
    public void Network_IsToldFromTheInternet(string host, bool inNetwork) => Surroundings.IsInNetwork(host).ShouldBe(inNetwork);

    [Fact]
    public void Stages_OnOneMachine_AreOneDevice_AndOneFailureShows()
    {
        static StageDto Stage(string name, string reach, string? target, string? address) =>
            new(Guid.NewGuid(), name, 1, "Test", reach, target, null, null, null, address, null, null, false, [], false);
        var (a, b, c) = (Stage("test", "Ssh", "me@box", null), Stage("staging", "Docker", "ssh://me@box", null), Stage("live", "Address", null, "https://shop.example.com/x"));
        var project = new ProjectDetailDto(Guid.NewGuid(), "Shop", string.Empty, null, false, "Open", "Manual", DateTimeOffset.UtcNow, [], []);

        var devices = Surroundings.Of([], [], [new ProjectSetup(project, [a, b, c])], new Dictionary<Guid, string>(),
            new Dictionary<Guid, StageStateDto?> { [a.Id] = new(true, null, ""), [b.Id] = new(false, null, ""), [c.Id] = new(true, null, "") }, new Dictionary<Guid, InferenceStateDto?>());

        devices.Where(d => d.Kind == NodeKind.Stage).Select(d => (d.Name, d.InNetwork, d.State, d.Uses.Count))
            .ShouldBe([("box", true, NodeState.Bad, 2), ("shop.example.com", false, NodeState.Good, 1)]);
    }

    private sealed class Backend : HttpMessageHandler
    {
        public Dictionary<string, string> Answers { get; } = [];

        public List<string> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = $"{request.Method} {request.RequestUri!.AbsolutePath.TrimStart('/')}";
            this.Sent.Add(key + " " + (request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            var answer = this.Answers.GetValueOrDefault(key);
            var status = answer is null ? HttpStatusCode.NotFound : answer.StartsWith("400 ", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
            return new HttpResponseMessage(status) { Content = new StringContent(status == HttpStatusCode.BadRequest ? answer![4..] : answer ?? "", Encoding.UTF8, "application/json") };
        }
    }
}
