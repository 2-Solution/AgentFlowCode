namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the run question panel: a choice question renders its choice
/// buttons, a free-text question (ADR 0024) renders an input field with a
/// submit button instead.
/// </summary>
public sealed class RunQuestionPanelTests
{
    [Fact]
    public void Render_ChoiceQuestion_RendersChoiceButtonsWithoutInput()
    {
        using var context = new BunitContext();

        var cut = context.Render<RunQuestionPanel>(parameters => parameters
            .Add(p => p.Question, new QuestionDto(
                Guid.NewGuid(), "code-reviewer", "Approve the implementation?",
                ["approve", "revise"], "Ask", null, DateTimeOffset.UtcNow, null, false)));

        cut.FindAll(".question-choices button").Count.ShouldBe(2);
        cut.Markup.ShouldContain("approve");
        cut.Markup.ShouldContain("revise");
        cut.FindAll("input.af-input").Count.ShouldBe(0);
    }

    [Fact]
    public void Render_FreeTextQuestion_RendersAnswerInputWithDisabledSubmit()
    {
        using var context = new BunitContext();

        var cut = context.Render<RunQuestionPanel>(parameters => parameters
            .Add(p => p.Question, new QuestionDto(
                Guid.NewGuid(), "architect", "What is your understanding of the requirements?",
                [], "Ask", null, DateTimeOffset.UtcNow, null, false)));

        var input = cut.Find("input.af-input");
        input.ShouldNotBeNull();
        input.GetAttribute("maxlength").ShouldBe("4000");

        var submit = cut.Find(".question-answer button");
        submit.HasAttribute("disabled").ShouldBeTrue();

        cut.FindAll(".question-choices button").Count.ShouldBe(1); // submit only
    }

    [Fact]
    public void Submit_WithTypedText_InvokesAnswerWithTrimmedText()
    {
        using var context = new BunitContext();
        string? received = null;

        var cut = context.Render<RunQuestionPanel>(parameters => parameters
            .Add(p => p.Question, new QuestionDto(
                Guid.NewGuid(), "architect", "What is your understanding of the requirements?",
                [], "Ask", null, DateTimeOffset.UtcNow, null, false))
            .Add(p => p.OnAnswer, value => received = value));

        cut.Find("input.af-input").Change("  Billing must stay reversible.  ");
        var submit = cut.Find(".question-answer button");
        submit.HasAttribute("disabled").ShouldBeFalse();
        submit.Click();

        received.ShouldBe("Billing must stay reversible.");
    }

    [Fact]
    public void Render_QuestionPanel_CarriesOverlayAnchorClass()
    {
        // Issue #15: in the run view the panel anchors bottom-right over the
        // canvas; the overlay hook class must be part of the component
        // markup (the positioning lives in the app.css media query).
        using var context = new BunitContext();

        var cut = context.Render<RunQuestionPanel>(parameters => parameters
            .Add(p => p.Question, new QuestionDto(
                Guid.NewGuid(), "code-reviewer", "Approve the implementation?",
                ["approve", "revise"], "Ask", null, DateTimeOffset.UtcNow, null, false)));

        var root = cut.Find(".question-modal");
        root.ClassList.Contains("run-question-overlay").ShouldBeTrue();
    }

    [Fact]
    public void Render_WithError_ShowsTheError()
    {
        using var context = new BunitContext();

        var cut = context.Render<RunQuestionPanel>(parameters => parameters
            .Add(p => p.Question, new QuestionDto(
                Guid.NewGuid(), "architect", "What is your understanding of the requirements?",
                [], "Ask", null, DateTimeOffset.UtcNow, null, false))
            .Add(p => p.Error, "The run is no longer active; reload the page."));

        cut.Find(".validation-errors").TextContent.ShouldContain("no longer active");
    }
}
