namespace AgentFlowCode.UnitTests.Execution;

using System.Net;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

/// <summary>Files a run leaves and the load generator (issue #41).</summary>
public sealed class RunResultsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("afc-results").FullName;
    private readonly Guid run = Guid.NewGuid();

    private RunResults Results(int maxFiles = 500) =>
        new(Options.Create(new ResultOptions { Root = Path.Combine(this.root, "kept"), MaxFiles = maxFiles }), NullLogger<RunResults>.Instance);

    [Fact]
    public void Keep_NumbersTheExecutions_AndFollowsNoLink()
    {
        var source = Directory.CreateDirectory(Path.Combine(this.root, "source", "report")).Parent!.FullName;
        File.WriteAllText(Path.Combine(source, "report", "index.html"), "report");
        File.WriteAllText(Path.Combine(this.root, "secret"), "secret");
        File.CreateSymbolicLink(Path.Combine(source, "link.txt"), Path.Combine(this.root, "secret"));
        Directory.CreateSymbolicLink(Path.Combine(source, "all"), this.root);
        var results = this.Results();

        results.Keep(this.run, "e2e", source).ShouldBe(1);
        results.Keep(this.run, "e2e", source).ShouldBe(1);

        results.List(this.run).Select(f => f.Path).ShouldBe(["e2e/1/report/index.html", "e2e/2/report/index.html"]);
        results.List(Guid.NewGuid()).ShouldBeEmpty();
    }

    [Fact]
    public void Keep_StopsAtTheLimit()
    {
        var source = Directory.CreateDirectory(Path.Combine(this.root, "many")).FullName;
        for (var i = 0; i < 5; i++)
        {
            File.WriteAllText(Path.Combine(source, $"{i}.txt"), "x");
        }

        this.Results(maxFiles: 3).Keep(this.run, "e2e", source).ShouldBe(3);
    }

    [Theory]
    [InlineData("../../secret")]
    [InlineData("/etc/passwd")]
    [InlineData("step/1/missing.txt")]
    public void Find_StaysInTheRun(string path)
    {
        File.WriteAllText(Path.Combine(this.root, "secret"), "secret");
        var results = this.Results();
        results.Write(this.run, "step", new Dictionary<string, string> { ["a.txt"] = "x" });

        results.Find(this.run, "step/1/a.txt").ShouldNotBeNull();
        results.Find(this.run, path).ShouldBeNull();
        results.Find(Guid.NewGuid(), "step/1/a.txt").ShouldBeNull();
    }

    [Fact]
    public void Design_IsTakenFromTheAnswer()
    {
        var files = DesignFiles.Extract("Two screens.\n```design sign-in.html\n<h1>Sign in</h1>\n<p>x</p>\n```\ntext\n```design ../evil.html\nno\n```\n```html\nno\n```");

        files.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, string>("sign-in.html", "<h1>Sign in</h1>\n<p>x</p>"));
    }

    [Fact]
    public async Task Load_CountsFailuresAndTimes()
    {
        using var http = new HttpClient(new EveryFourthFails());

        var report = await LoadGenerator.RunAsync(http, new Uri("http://stage/"), new LoadSpec("/", 2, 1, 500, 1), TestContext.Current.CancellationToken);

        report.Requests.ShouldBeGreaterThan(8);
        report.ErrorPercent.ShouldBeInRange(15, 35);
        report.Errors.Keys.ShouldBe(["HTTP 503"]);
        report.P50.ShouldBeLessThanOrEqualTo(report.P95);
    }

    public void Dispose() => Directory.Delete(this.root, recursive: true);

    private sealed class EveryFourthFails : HttpMessageHandler
    {
        private int count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(5, cancellationToken);
            return new HttpResponseMessage(Interlocked.Increment(ref this.count) % 4 == 0 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        }
    }
}
