namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using Shouldly;
using Xunit;

/// <summary>Tests for the option question an agent proposes in its answer (ADR 0029).</summary>
public sealed class AgentQuestionProposalTests
{
    [Fact]
    public void Extract_ValidBlock_ReturnsOptionsAndRemovesTheBlock()
    {
        const string answer = """
            Two ways are possible.

            ```agent-question
            {"question": "Which one?", "choices": [{"label": "Soft delete", "detail": "Reversible."}, {"label": "Hard delete"}], "recommended": "soft delete"}
            ```
            """;

        var (content, proposals, unreadable) = AgentQuestionProposal.Extract(answer);

        content.ShouldBe("Two ways are possible.");
        unreadable.ShouldBeFalse();
        var proposal = proposals.ShouldHaveSingleItem();
        proposal.Question.ShouldBe("Which one?");
        proposal.Choices.ShouldBe([new("Soft delete", "Reversible."), new("Hard delete", null)]);
        proposal.Recommended.ShouldBe("Soft delete");
    }

    [Theory]
    [InlineData("```agent-question\nnot json\n```")]
    [InlineData("```agent-question\n{\"choices\": null}\n```")]
    [InlineData("```agent-question\n{\"choices\": [{\"label\": \"only one\"}]}\n```")]
    [InlineData("```agent-question\n{\"question\": \"cut off")]
    [InlineData("```agent-question\n{\"choices\": [{\"label\": \"same\"}, {\"label\": \"Same\"}]}\n```")]
    public void Extract_WithoutUsableBlock_KeepsTheAnswer(string answer)
    {
        var (content, proposals, unreadable) = AgentQuestionProposal.Extract(answer);

        // The question must not get lost: the declared one is asked instead.
        content.ShouldBe(answer);
        proposals.ShouldBeEmpty();
        unreadable.ShouldBeTrue();
    }

    [Fact]
    public void Extract_NoBlock_MeansNoOpenPoints()
    {
        var (content, proposals, unreadable) = AgentQuestionProposal.Extract("All clear.");

        content.ShouldBe("All clear.");
        proposals.ShouldBeEmpty();
        unreadable.ShouldBeFalse();
    }

    [Fact]
    public void Extract_SeveralBlocks_ReturnsEveryQuestion()
    {
        var one = new AgentQuestionProposal("One?", [new("a", null), new("b", null)], "a").ToBlock();
        var two = new AgentQuestionProposal("Two?", [new("c", null), new("d", null)], null).ToBlock();

        var (content, proposals, _) = AgentQuestionProposal.Extract($"Text\n\n{one}\n\n{two}");

        content.ShouldBe("Text");
        proposals.Select(p => p.Question).ShouldBe(["One?", "Two?"]);
    }

    [Fact]
    public void Extract_UnknownRecommendation_IsDropped()
    {
        var block = new AgentQuestionProposal("Q", [new("a", null), new("b", null)], "c").ToBlock();

        AgentQuestionProposal.Extract(block).Proposals.Single().Recommended.ShouldBeNull();
    }
}
