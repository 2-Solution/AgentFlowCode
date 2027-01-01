namespace AgentFlowCode.UnitTests;

using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

public sealed class LineDiffTests
{
    [Theory]
    [InlineData("a\nb\nc", "a\nb\nc", " a| b| c")]
    [InlineData("a\nb\nc", "a\nx\nc", " a|-b|+x| c")]
    [InlineData("a\nc", "a\nb\nc\n", " a|+b| c")]
    [InlineData("a\r\nb", "a", " a|-b")]
    public void Compare_ShowsWhatCameAndWent(string before, string after, string expected) =>
        string.Join('|', LineDiff.Compare(before, after).Select(l => $"{l.Kind}{l.Text}")).ShouldBe(expected);
}
