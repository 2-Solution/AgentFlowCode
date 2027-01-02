namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Hints;
using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>Facts the system collects without an AI, and addresses on devices (ADR 0069, 0070).</summary>
public sealed class SignalTests
{
    [Theory]
    [InlineData("mergePullRequest", null, true)]
    [InlineData("mergePullRequest", "awaitChecks", false)]
    [InlineData("openPullRequest", null, false)]
    public void AWorkflowThatMerges_NeedsSomethingThatTests(string last, string? between, bool isUntested)
    {
        static WorkflowAction Step(string operation) => new("System", operation, operation, null, null) { System = new SystemSpec(operation, [], null, 0) };
        List<WorkflowAction> steps = [.. between is null ? [] : new[] { Step(between) }, Step(last)];

        SignalFinder.DeliversUntested(new WorkflowDefinitionModel("Workflow", "x", "X", "", new WorkflowTrigger("OnTaskCreated"), null, steps)).ShouldBe(isUntested);
    }

    [Theory]
    [InlineData("https://build.example.org", "build.example.org", 443)]
    [InlineData("192.168.1.20:22", "192.168.1.20", 22)]
    [InlineData("[::1]:8080", "::1", 8080)]
    [InlineData("https://ada:secret@build.example.org", null, 0)]
    [InlineData("build.example.org", null, 0)]
    [InlineData("file:///etc/passwd", null, 0)]
    public void ADevice_IsAUrlOrAHostWithAPort(string address, string? host, int port) =>
        DeviceAddress.Read(address).ShouldBe(host is null ? null : (host, port));

    [Theory]
    [InlineData(null, "https://a.org", "")]
    [InlineData("/shop", "https://a.org/shop", "/shop")]
    [InlineData("https://other.org/x", "https://other.org/x", "https://other.org/x")]
    [InlineData("https://a.org.evil.org/x", "https://a.org.evil.org/x", "https://a.org.evil.org/x")]
    public void AnAddressOnADevice_IsKeptAsAPath(string? given, string whole, string kept)
    {
        DeviceAddress.On("https://a.org/", given).ShouldBe(whole);
        DeviceAddress.Without("https://a.org/", whole).ShouldBe(kept);
        DeviceAddress.On("https://a.org/", kept).ShouldBe(whole);
    }
}
