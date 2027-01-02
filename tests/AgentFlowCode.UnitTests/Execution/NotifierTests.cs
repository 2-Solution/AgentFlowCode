namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using NSubstitute;
using System.Net;
using AgentFlowCode.Infrastructure.Notifications;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

/// <summary>Messages to people (issue #39, ADR 0047).</summary>
public sealed class NotifierTests : HttpMessageHandler, IHttpClientFactory
{
    private const string Variable = "AFC_TEST_WEBHOOK";
    private HttpStatusCode status = HttpStatusCode.OK;
    private readonly List<Connection> connections = [];
    private string body = string.Empty;

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    [Theory]
    [InlineData("text", "\"text\":\"Title\\nLook\\n\\nhttps://flow.example/tasks/")]
    [InlineData("teams", "AdaptiveCard")]
    public async Task Webhook_GetsTheMessageWithALink(string format, string expected)
    {
        (await this.SendAsync(format, "team")).ShouldBeNull();
        this.body.ShouldContain(expected);
    }

    [Fact]
    public async Task Problems_AreToldWithoutTheAddress()
    {
        this.status = HttpStatusCode.Forbidden;
        (await this.SendAsync("text", "team")).ShouldBe("the channel answered 403");
        (await this.SendAsync("text", "other")).ShouldNotBeNull().ShouldContain("no channel 'other'");
    }

    /// <summary>A channel that is a resource (ADR 0074).</summary>
    [Theory]
    [InlineData(ConnectionKind.Chat, "\"text\":\"Title")]
    [InlineData(ConnectionKind.Teams, "AdaptiveCard")]
    public async Task AConnectedChannel_IsUsed_ButOnlyByItsProjects(ConnectionKind kind, string expected)
    {
        Environment.SetEnvironmentVariable(Variable, "https://chat.example/secret");
        var project = Guid.NewGuid();
        this.connections.Add(new Connection { Name = "Team", Kind = kind, CredentialEnvVar = Variable, ProjectIds = [project] });

        (await this.SendAsync("text", "team", Guid.NewGuid())).ShouldNotBeNull().ShouldContain("not for this project");
        (await this.SendAsync("text", "team")).ShouldNotBeNull();
        this.body.ShouldBeEmpty("the one of the same name in the settings must not take its place");
        (await this.SendAsync("text", "team", project)).ShouldBeNull();
        this.body.ShouldContain(expected);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Content!.Headers.ContentLength.ShouldNotBeNull();
        this.body = await request.Content!.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(this.status);
    }

    private async Task<string?> SendAsync(string format, string channel, Guid? project = null)
    {
        Environment.SetEnvironmentVariable(Variable, "https://chat.example/secret");
        var options = new NotificationOptions { PublicUrl = "https://flow.example/", Channels = { ["team"] = new NotificationChannel { UrlEnvVar = Variable, Format = format } } };
        var store = NSubstitute.Substitute.For<IConnectionStore>();
        store.ListAsync(default).ReturnsForAnyArgs(this.connections);
        return await new Notifier(this, Options.Create(options), store, NullLogger<Notifier>.Instance)
            .SendAsync(project, channel, "Title", "Look", Guid.NewGuid(), TestContext.Current.CancellationToken);
    }
}
