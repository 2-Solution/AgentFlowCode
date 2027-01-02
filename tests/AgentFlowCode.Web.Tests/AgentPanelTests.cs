namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>An agent is signed in and let through the proxy on the page (ADR 0072).</summary>
public sealed class AgentPanelTests : IDisposable
{
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public AgentPanelTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
    }

    public void Dispose() => this.context.Dispose();

    private IRenderedComponent<AgentPanel> Panel(AgentSignInDto agent) => this.context.Render<AgentPanel>(p => p.Add(a => a.Agent, agent));

    [Fact]
    public void ASignIn_ShowsWhatTheProgramSays_AndSendsTheCode()
    {
        this.backend.Answers["POST api/agents/claude/sign-in"] = """{"isRunning":true,"text":"Open the address","links":["https://claude.ai/oauth?x=1"]}""";
        this.backend.Answers["POST api/agents/claude/sign-in/input"] = "";
        var cut = this.Panel(new AgentSignInDto("claude", null, null, Access: "subscription"));

        cut.Find(".agent-login .btn-primary").Click();

        cut.Find(".login-says").TextContent.ShouldBe("Open the address");
        cut.Find(".agent-login a").GetAttribute("href").ShouldBe("https://claude.ai/oauth?x=1");
        cut.Find(".agent-login input").GetAttribute("type").ShouldBe("password");
        cut.Find(".agent-login input").Input("abc#1");
        cut.Find(".agent-login form").Submit();
        this.backend.Sent.ShouldContain("""POST api/agents/claude/sign-in/input {"text":"abc#1"}""");
        cut.Find(".agent-login input").GetAttribute("value").ShouldBeNullOrEmpty();
    }

    [Theory]
    [InlineData("opencode")]
    [InlineData("codex")] // The server says that it cannot.
    public void WhereItNeedsATerminal_TheCommandIsShown(string harness)
    {
        var cut = this.Panel(new AgentSignInDto(harness, null, null, Access: "subscription"));
        if (harness == "codex")
        {
            cut.Find(".agent-login .btn-primary").Click();
        }

        cut.Find(".agent-login").TextContent.ShouldContain("agents agent-login " + harness);
    }

    [Fact]
    public void AnInferenceServerTheProxyKeepsAway_IsLetThroughByAClick()
    {
        this.backend.Answers["POST api/agent-hosts"] = "";
        var cut = this.Panel(new AgentSignInDto("claude", "the proxy refuses", null, Access: "endpoint", Endpoint: "House", EndpointUrl: "http://llm.lan:8080/v1", Blocked: "http://llm.lan:8080/v1"));

        cut.Markup.ShouldContain("llm.lan:8080");
        cut.FindAll("button").Single(b => b.TextContent == "Let the agents reach it").Click();

        this.backend.Sent.ShouldContain("""POST api/agent-hosts {"address":"http://llm.lan:8080/v1"}""");
    }
}
