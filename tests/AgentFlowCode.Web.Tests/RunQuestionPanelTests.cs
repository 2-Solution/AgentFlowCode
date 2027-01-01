namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the question dialog (ADR 0024, ADR 0029, ADR 0030): one branch
/// per choice with the agent's reasoning, a typed answer, and the keys.
/// </summary>
public sealed class RunQuestionPanelTests : IDisposable
{
    private readonly BunitContext context = new();
    private string? received;

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void ChoiceQuestion_ShowsABranchPerChoiceAndNoInput()
    {
        var cut = this.Render(Question(["approve", "revise"]));

        cut.FindAll(".dc-branch").Count.ShouldBe(2);
        cut.FindAll("textarea").ShouldBeEmpty();
        cut.FindAll(".dc-branch")[1].Click();
        this.received.ShouldBe("revise");
    }

    [Fact]
    public void Choices_ShowTheReasonsAndTheRecommendation()
    {
        var cut = this.Render(Question(["small", "large"]) with
        {
            RecommendedChoice = "small",
            ChoiceDetails = new Dictionary<string, string> { ["large"] = "More to review." },
        });

        cut.FindAll(".dc-leaf").Single().TextContent.ShouldBe("More to review.");
        cut.Find(".dc-branch.is-recommended").TextContent.ShouldContain("Agent's pick");
    }

    [Fact]
    public void ForeignRecommendation_IsNotShown() =>
        this.Render(Question(["a", "b"]) with { RecommendedChoice = "c" }).Markup.ShouldNotContain("Agent's pick");

    [Theory]
    [InlineData("2", "large")]
    [InlineData("3", null)]
    [InlineData("0", null)]
    public void DigitKeys_PickAChoice(string key, string? expected)
    {
        this.Render(Question(["small", "large"])).Find(".question-dialog").KeyDown(key);

        this.received.ShouldBe(expected);
    }

    [Fact]
    public void Other_OpensWithItsKeyAndSendsTheTypedAnswer()
    {
        var cut = this.Render(Question(["small", "large"]) with { AllowsFreeText = true });

        cut.Find(".question-dialog").KeyDown("o");
        cut.Find("textarea").Input("only the API");
        cut.Find("textarea").KeyDown("Enter");

        this.received.ShouldBe("only the API");
    }

    [Fact]
    public void FreeTextQuestion_SendsTheTrimmedText()
    {
        var cut = this.Render(Question([]));
        cut.Find("textarea").GetAttribute("maxlength").ShouldBe("4000");
        cut.Find(".question-answer button").HasAttribute("disabled").ShouldBeTrue();

        cut.Find("textarea").Input("  Billing must stay reversible.  ");
        cut.Find(".question-answer button").Click();

        this.received.ShouldBe("Billing must stay reversible.");
    }

    [Fact]
    public void Feedback_ShowsOnlyTheTextField_AndCanBeClosed()
    {
        var closed = false;
        var cut = this.context.Render<RunQuestionPanel>(p => p
            .Add(x => x.Question, Question(["approve"]) with { AllowsFreeText = true }).Add(x => x.IsFeedback, true)
            .Add(x => x.OnClose, () => closed = true).Add(x => x.OnAnswer, a => this.received = a));

        cut.FindAll(".dc-branch").ShouldBeEmpty();
        cut.Find("textarea").Input("cover refunds");
        cut.Find("textarea").KeyDown("Enter");
        this.received.ShouldBe("cover refunds");
        cut.Find("textarea").KeyDown("Escape");
        closed.ShouldBeTrue();
    }

    [Fact]
    public void Error_IsShown()
    {
        var cut = this.context.Render<RunQuestionPanel>(p => p
            .Add(x => x.Question, Question([])).Add(x => x.Error, "The run is no longer active; reload the page."));

        cut.Find("[role=alert]").TextContent.ShouldContain("no longer active");
    }

    private static QuestionDto Question(IReadOnlyList<string> choices) =>
        new(Guid.NewGuid(), "architect", "How far?", choices, "Ask", null, DateTimeOffset.UtcNow, null, false);

    private IRenderedComponent<RunQuestionPanel> Render(QuestionDto question) =>
        this.context.Render<RunQuestionPanel>(p => p.Add(x => x.Question, question).Add(x => x.OnAnswer, a => this.received = a));
}
