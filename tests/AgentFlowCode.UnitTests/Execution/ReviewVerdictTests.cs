namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using Shouldly;
using Xunit;

/// <summary>Tests for the structured verdict of a review (ADR 0031).</summary>
public sealed class ReviewVerdictTests
{
    [Fact]
    public void Extract_ReadsTheLastBlock_AndRemovesIt()
    {
        var block = new ReviewVerdict([new("Race", "Two writers.", true), new("Naming", null, false)]).ToBlock();

        var (content, verdict) = ReviewVerdict.Extract($"Looks mostly fine.\n\n{block}");

        content.ShouldBe("Looks mostly fine.");
        verdict.IsIncomplete.ShouldBeFalse();
        verdict.Blocking.Single().Title.ShouldBe("Race");
        verdict.Describe().ShouldBe($"- [blocking] Race: Two writers.{Environment.NewLine}- [note] Naming");
    }

    [Theory]
    [InlineData("LGTM")]
    [InlineData("```review-findings\nnot json\n```")]
    [InlineData("```review-findings\n{}\n```")]
    [InlineData("```review-findings\n{\"findings\": [{\"title\": \"no severity\"}]}\n```")]
    public void Extract_WithoutAReadableVerdict_IsIncomplete_NeverPassed(string answer) =>
        ReviewVerdict.Extract(answer).Verdict.IsIncomplete.ShouldBeTrue();

    [Fact]
    public void Combine_OneMissingVerdict_MakesItIncomplete()
    {
        ReviewVerdict.Combine([new([]), null])!.IsIncomplete.ShouldBeTrue();
        ReviewVerdict.Combine([new([]), new([])])!.IsIncomplete.ShouldBeFalse();
        ReviewVerdict.Combine([null, null]).ShouldBeNull();
    }
}
