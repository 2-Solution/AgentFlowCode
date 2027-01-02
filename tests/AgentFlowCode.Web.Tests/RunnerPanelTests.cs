namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>How a runner gets registered and changed (issue #55).</summary>
public sealed class RunnerPanelTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-000000000031");
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public RunnerPanelTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
    }

    public void Dispose() => this.context.Dispose();

    [Theory]
    [InlineData("linux", "curl -fsSL https://raw.githubusercontent.com/2-Solution/AgentFlowCode/main/install/install.sh | sudo sh -s -- runner --control https://flow.example:5100 --code ABC")]
    [InlineData("windows-service", "& ([scriptblock]::Create((irm https://raw.githubusercontent.com/2-Solution/AgentFlowCode/main/install/install.ps1))) runner -Control https://flow.example:5100 -Code ABC -Service")]
    public void New_ShowsTheCommand_AndNothingElseGetsIntoTheShell(string system, string command)
    {
        this.backend.Answers["GET api/runners"] = "[]";
        this.backend.Answers["POST api/runners/codes"] = """{"code":"ABC","expiresAt":"2099-01-01T10:00:00Z"}""";
        var cut = this.context.Render<RunnerPanel>(p => p.Add(r => r.MayChange, true));

        cut.Find("#runner-control").Input("https://flow.example:5100/");
        cut.Find("#runner-system").Change(system);
        cut.Markup.Contains("without a sandbox", StringComparison.Ordinal).ShouldBe(system == "windows-service");
        cut.Find(".btn-primary").Click();

        cut.FindComponent<CopyText>().Instance.Text.ShouldBe(command);
        cut.Find("#runner-control").Input("https://flow.example:5100;rm$(x) '");
        cut.FindComponent<CopyText>().Instance.Text.ShouldNotContain(";rm");
        cut.FindComponent<CopyText>().Instance.Text.ShouldNotContain("$");
    }

    [Fact]
    public void Labels_AreSavedWithoutTheSystem_AndRemovingAsksFirst()
    {
        var runner = new RunnerDto(Id, "office", "linux", "1.0.0", ["linux", "gpu"], false, true, 1, 2, [], DateTimeOffset.UnixEpoch, null);
        this.backend.Answers[$"PUT api/runners/{Id}"] = "{}";
        this.backend.Answers[$"DELETE api/runners/{Id}"] = string.Empty;
        var cut = this.context.Render<RunnerPanel>(p => p.Add(r => r.Runner, runner).Add(r => r.MayChange, true));

        cut.Find(".net-state").TextContent.ShouldBe("1 of 2 steps");
        cut.Find("#runner-labels").GetAttribute("value").ShouldBe("gpu");
        cut.Find("#runner-labels").Change("gpu, big");
        cut.Find(".btn-primary").Click();
        this.backend.Sent.ShouldContain(s => s.StartsWith("PUT", StringComparison.Ordinal) && s.Contains("""["gpu","big"]""", StringComparison.Ordinal));

        cut.FindAll("button").Single(b => b.TextContent == "Remove").Click();
        this.backend.Sent.ShouldNotContain(s => s.StartsWith("DELETE", StringComparison.Ordinal));
        cut.Find(".btn-danger").Click();
        this.backend.Sent.ShouldContain(s => s.StartsWith("DELETE", StringComparison.Ordinal));
    }
}
