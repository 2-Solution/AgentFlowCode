namespace AgentFlowCode.Web.Tests;

using System.Text.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Which tools of a tool server agents get (issue #49).</summary>
public sealed class ToolChoiceTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-000000000049");
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public ToolChoiceTests() =>
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void ChosenTools_AreSaved_AndWhatIsNotOfferedAnyMoreIsDropped()
    {
        this.backend.Answers[$"GET api/connections/{Id}/tools"] = """[{"name":"find","description":"Finds.","changes":false},{"name":"drop","description":"Drops.","changes":true}]""";
        this.backend.Answers[$"PUT api/connections/{Id}"] = $$"""{"id":"{{Id}}","name":"Shelf"}""";
        var cut = this.Choice(["gone"], true);
        cut.Markup.ShouldContain("1 that read, 0 that change");

        cut.Find("button").Click();
        cut.Find("select[aria-label=find]").Change("read");
        cut.Find("select[aria-label=drop]").Change("change");
        cut.Find(".btn-primary").Click();

        var sent = JsonDocument.Parse(this.backend.Sent.Single(s => s.StartsWith("PUT", StringComparison.Ordinal))[$"PUT api/connections/{Id} ".Length..]).RootElement;
        sent.GetProperty("readTools").EnumerateArray().Select(t => t.GetString()).ShouldBe(["find"]);
        sent.GetProperty("changeTools").EnumerateArray().Select(t => t.GetString()).ShouldBe(["drop"]);
    }

    [Fact]
    public void WhoMayNotChoose_SeesOnlyWhatIsAccepted()
    {
        var cut = this.Choice([], false);

        cut.Markup.ShouldContain("No tool is accepted yet");
        cut.FindAll("button").ShouldBeEmpty();
    }

    private IRenderedComponent<ToolChoice> Choice(IReadOnlyList<string> read, bool mayChange) => this.context.Render<ToolChoice>(p => p
        .Add(c => c.Connection, new ConnectionDto(Id, "Shelf", "Mcp", "https://shelf.example/mcp", "token", null, true, [], [], mayChange, mayChange, read, []))
        .Add(c => c.MayChange, mayChange));
}
