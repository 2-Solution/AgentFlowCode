namespace AgentFlowCode.UnitTests.Execution;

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

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Content!.Headers.ContentLength.ShouldNotBeNull();
        this.body = await request.Content!.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(this.status);
    }

    private async Task<string?> SendAsync(string format, string channel)
    {
        Environment.SetEnvironmentVariable(Variable, "https://chat.example/secret");
        var options = new NotificationOptions { PublicUrl = "https://flow.example/", Channels = { ["team"] = new NotificationChannel { UrlEnvVar = Variable, Format = format } } };
        return await new Notifier(this, Options.Create(options), NullLogger<Notifier>.Instance)
            .SendAsync(channel, "Title", "Look", Guid.NewGuid(), TestContext.Current.CancellationToken);
    }
}
