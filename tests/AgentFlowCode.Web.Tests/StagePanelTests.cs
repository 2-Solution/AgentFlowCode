namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>The form for a stage of a project.</summary>
public sealed class StagePanelTests : IDisposable
{
    private static readonly Guid Project = Guid.Parse("00000000-0000-0000-0000-000000000041");
    private static readonly Guid Staging = Guid.Parse("00000000-0000-0000-0000-000000000042");
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public StagePanelTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
    }

    public void Dispose() => this.context.Dispose();

    /// <summary>Seen on a slow machine: saved before the suggested type was there, the form was refused.</summary>
    [Fact]
    public void Save_WaitsUntilTheFormHasItsType()
    {
        var devices = new TaskCompletionSource();
        this.backend.Answers[$"GET api/projects/{Project}/stages"] = """{"stages":[],"deployments":[],"approvers":[]}""";
        this.backend.Answers["GET api/stage-types"] = $$"""{"types":[{"id":"{{Staging}}","name":"Staging","isProduction":false}]}""";
        this.backend.Answers["GET api/devices"] = "[]";
        this.backend.Waits["GET api/devices"] = devices.Task;
        var cut = this.context.Render<StagePanel>(p => p.Add(s => s.ProjectId, Project));

        cut.Find("#stage-name").Change("staging");
        cut.Find(".btn-primary").HasAttribute("disabled").ShouldBeTrue();
        devices.SetResult();

        cut.WaitForAssertion(() => cut.Find(".btn-primary").HasAttribute("disabled").ShouldBeFalse());
        cut.Find(".btn-primary").Click();
        cut.WaitForAssertion(() => this.backend.Sent.Last(s => s.StartsWith("P", StringComparison.Ordinal)).ShouldContain(Staging.ToString()));
    }
}
