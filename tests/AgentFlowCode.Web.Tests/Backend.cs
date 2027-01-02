namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;

/// <summary>Answers of the API by method and path; what is missing is a 404, "400 ..." a refusal.</summary>
internal sealed class Backend : HttpMessageHandler
{
    public Dictionary<string, string> Answers { get; } = [];

    /// <summary>Answers that come only when the test says so.</summary>
    public Dictionary<string, Task> Waits { get; } = [];

    public List<string> Sent { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = $"{request.Method} {request.RequestUri!.AbsolutePath.TrimStart('/')}";
        this.Sent.Add(key + " " + (request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        await this.Waits.GetValueOrDefault(key, Task.CompletedTask);
        var answer = this.Answers.GetValueOrDefault(key);
        var status = answer is null ? HttpStatusCode.NotFound : answer.StartsWith("400 ", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
        return new HttpResponseMessage(status) { Content = new StringContent(status == HttpStatusCode.BadRequest ? answer![4..] : answer ?? "", Encoding.UTF8, "application/json") };
    }
}
