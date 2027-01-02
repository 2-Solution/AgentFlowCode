namespace AgentFlowCode.Web.Tests;

using System.Text.Json;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>The pages of the step types people made, and their fields in the designer (issue #90).</summary>
public sealed class StepTypePageTests : IDisposable
{
    private const string Yaml = "kind: Step\nid: count\ntitle: Count lines\ninputs: [{ name: word, label: Word, default: todo }, { name: size, type: choice, choices: [small, big], required: true }]\nresults: [{ name: lines, type: number }]\nscript: echo";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public StepTypePageTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.backend.Answers["GET api/projects"] = "[]";
        this.Types(true, (1, Yaml));
    }

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void Form_SavesTheWholeFile_AsANewVersion()
    {
        this.backend.Answers["PUT api/step-types/count"] = this.Type((2, Yaml), (1, Yaml));
        var cut = this.Page("count");

        cut.Find("#step-id").HasAttribute("readonly").ShouldBeTrue();
        cut.Find("#step-minutes").Change("30");
        cut.Find(".step-edit-main section:nth-of-type(4) > .btn").Click(); // Add a result
        cut.FindAll(".step-fields")[1].QuerySelectorAll("tbody tr").Length.ShouldBe(2);
        cut.FindAll(".step-fields")[1].QuerySelectorAll("tbody tr")[1].QuerySelector("input")!.Change("words");
        cut.Find(".page-sub-end .btn-primary").Click();

        var sent = JsonDocument.Parse(this.backend.Sent.Single(s => s.StartsWith("PUT", StringComparison.Ordinal))["PUT api/step-types/count ".Length..]).RootElement;
        sent.GetProperty("basedOn").GetInt32().ShouldBe(1);
        var type = StepDefinition.Parse(sent.GetProperty("yaml").GetString()!);
        (type.TimeoutMinutes, type.Title, type.Inputs[1].Choices.Count).ShouldBe((30, "Count lines", 2));
        type.Results.Select(r => r.Name).ShouldBe(["lines", "words"]);
        cut.Find("[role=status]").TextContent.ShouldContain("version 2");
    }

    [Fact]
    public void New_GetsItsIdFromTheName_AndSaysWhatIsMissing()
    {
        this.backend.Answers["PUT api/step-types/write-it"] = "400 {\"errors\":[\"no\"]}";
        var cut = this.Page("new");

        cut.Find(".page-sub-end .btn-primary").Click();
        cut.Find("[role=alert]").TextContent.ShouldContain("'id'");
        cut.Find("#step-title").Change("Write it!");
        cut.Find(".page-sub-end .btn-primary").Click();

        this.backend.Sent.ShouldContain(s => s.StartsWith("PUT api/step-types/write-it", StringComparison.Ordinal));
        cut.Find("[role=alert]").TextContent.ShouldBe("no");
    }

    [Fact]
    public void New_SaysAtItsOwnAddress_ThatItIsSaved()
    {
        this.backend.Answers["PUT api/step-types/count-it"] = this.Type((1, Yaml));
        var cut = this.Page("new");
        cut.Find("#step-title").Change("Count it");
        cut.Find(".page-sub-end .btn-primary").Click();
        this.context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.ShouldEndWith("/step-types/count-it?saved=true");

        this.Page("count").Find("[role=status]").TextContent.ShouldBe("Saved as version 1.");
    }

    [Fact]
    public void File_ThatCannotBeRead_IsNotLeft()
    {
        var cut = this.Page("count");

        cut.FindAll(".wf-tabs .btn")[1].Click();
        cut.Find("textarea").Change("kind: Step\nid: count");
        cut.FindAll(".wf-tabs .btn")[0].Click();

        cut.Find("[role=alert]").TextContent.ShouldContain("either");
        cut.FindAll("#step-title").ShouldBeEmpty();
    }

    [Fact]
    public void WhoMayNotChange_OnlySees()
    {
        this.Types(false, (1, Yaml));
        var cut = this.Page("count");

        cut.Find("fieldset").HasAttribute("disabled").ShouldBeTrue();
        cut.FindAll(".btn-primary").ShouldBeEmpty();
        this.context.Render<StepTypesPage>().FindAll(".btn-primary").ShouldBeEmpty();
    }

    [Fact]
    public void Designer_OffersTheNewestVersion_AndMakesTheFieldsOfTheType()
    {
        var own = OwnSteps.For(JsonSerializer.Deserialize<AgentFlowCode.Api.Contracts.StepTypesResponse>(this.Response(true, (2, Yaml.Replace("name: word, label: Word", "name: term", StringComparison.Ordinal)), (1, Yaml)), JsonSerializerOptions.Web), null);
        own.Newest.ShouldHaveSingleItem().Version.ShouldBe(2);
        var spec = WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse("kind: Workflow\nid: own\ntitle: Own\ntrigger: { kind: OnTaskCreated }\nactions:\n  - { kind: Step, id: lines, uses: count@1, with: { word: fix, size: big } }\n"));
        var node = spec.Nodes[0];
        var cut = this.context.Render<OwnStepFields>(p => p.AddCascadingValue(own).Add(f => f.Node, node).Add(f => f.Workflow, spec));

        cut.Find("#own-word").GetAttribute("placeholder").ShouldBe("todo");
        cut.Find("#own-word").Change("later");
        cut.Find("#own-size").Change("");
        cut.Find(".error-text").TextContent.ShouldContain("'size' is missing");
        node.System!.With.ShouldBe(new Dictionary<string, string> { ["word"] = "later" });

        // A newer version keeps the values it still asks for.
        cut.Find(".own-step-newer .btn").Click();
        (node.System.Uses, node.System.With!.Count).ShouldBe(("count@2", 0));
        cut.Find("#own-term").ShouldNotBeNull();
    }

    private IRenderedComponent<StepTypePage> Page(string key) => this.context.Render<StepTypePage>(p => p.Add(s => s.Key, key));

    private void Types(bool mayChange, params (int Number, string Yaml)[] versions) => this.backend.Answers["GET api/step-types"] = this.Response(mayChange, versions);

    private string Response(bool mayChange, params (int Number, string Yaml)[] versions) => $$"""{"types":[{{this.Type(versions)}}],"mayChange":{{(mayChange ? "true" : "false")}}}""";

    private string Type(params (int Number, string Yaml)[] versions) =>
        JsonSerializer.Serialize(new { key = "count", projectId = (Guid?)null, versions = versions.Select(v => new { number = v.Number, yaml = v.Yaml, createdAt = DateTimeOffset.UnixEpoch, createdBy = "ada" }), usedBy = Array.Empty<object>() });
}
