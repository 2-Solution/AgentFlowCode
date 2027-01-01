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

        var (content, proposal) = AgentQuestionProposal.Extract(answer);

        content.ShouldBe("Two ways are possible.");
        proposal.ShouldNotBeNull();
        proposal!.Question.ShouldBe("Which one?");
        proposal.Choices.ShouldBe([new("Soft delete", "Reversible."), new("Hard delete", null)]);
        proposal.Recommended.ShouldBe("Soft delete");
    }

    [Theory]
    [InlineData("no block at all")]
    [InlineData("```agent-question\nnot json\n```")]
    [InlineData("```agent-question\n{\"choices\": null}\n```")]
    [InlineData("```agent-question\n{\"choices\": [{\"label\": \"only one\"}]}\n```")]
    [InlineData("```agent-question\n{\"choices\": [{\"label\": \"same\"}, {\"label\": \"Same\"}]}\n```")]
    public void Extract_WithoutUsableBlock_KeepsTheAnswer(string answer)
    {
        var (content, proposal) = AgentQuestionProposal.Extract(answer);

        content.ShouldBe(answer);
        proposal.ShouldBeNull();
    }

    [Fact]
    public void Extract_UnknownRecommendation_IsDropped()
    {
        var block = new AgentQuestionProposal("Q", [new("a", null), new("b", null)], "c").ToBlock();

        AgentQuestionProposal.Extract(block).Proposal!.Recommended.ShouldBeNull();
    }
}
