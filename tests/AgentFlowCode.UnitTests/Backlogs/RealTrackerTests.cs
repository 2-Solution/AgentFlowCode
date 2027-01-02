namespace AgentFlowCode.UnitTests.Backlogs;

using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Infrastructure.Backlogs;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// The connectors against the real servers, started by tools/test-trackers.sh
/// (ADR 0057). Without it there is no server, and the tests are left out.
/// </summary>
public sealed class RealTrackerTests
{
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private string changed = string.Empty;
    private readonly IHttpClientFactory clients = Substitute.For<IHttpClientFactory>();

    public RealTrackerTests() => this.clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }));

    /// <summary>A ticket of our own, in a project that has others.</summary>
    [Theory]
    [InlineData(BacklogSourceType.Gitea, "GITEA", "ada/web")]
    [InlineData(BacklogSourceType.Gitea, "FORGEJO", "ada/web")]
    [InlineData(BacklogSourceType.Redmine, "REDMINE", "shop")]
    [InlineData(BacklogSourceType.OpenProject, "OPENPROJECT", "shop")]
    [InlineData(BacklogSourceType.YouTrack, "YOUTRACK", "SHOP")]
    public async Task ATicket_IsReadChangedAndFinished(BacklogSourceType type, string server, string key)
    {
        var backlog = new ProjectBacklog { SourceType = type, BaseUrl = Address(server), ProjectKey = key, TokenEnvVar = $"AFC_TEST_{server}_TOKEN", WritesBack = true };
        var title = "Größe <b> " + Guid.NewGuid().ToString("N");
        var source = new BacklogSourceFactory(Substitute.For<IBacklogItemStore>(), this.clients).Create(type);
        async Task<BacklogItem?> ReadAsync()
        {
            var result = await source.GetItemsAsync(backlog, this.token);
            (result.State, result.IsComplete).ShouldBe(("connected", true));
            return result.Items.SingleOrDefault(i => i.Title == title);
        }

        await this.NewTicketAsync(backlog, title);
        var item = (await ReadAsync()).ShouldNotBeNull();
        (item.Description, item.State).ShouldBe(("text", BacklogItemState.Open));
        var tracker = new Trackers(this.clients).For(backlog);

        await tracker.CommentAsync(item.ExternalId!, "A comment", this.token);
        var ticket = (await tracker.ReadAsync(item.ExternalId!, this.token)).ShouldNotBeNull();
        (ticket.Title, ticket.Text).ShouldBe((title, "text"));
        if (type.Can(TrackerAbility.ReadComments))
        {
            (await tracker.CommentsAsync(item.ExternalId!, this.token)).ShouldContain(c => c.Text.Contains("A comment"));
        }

        await tracker.SetStateAsync(item.ExternalId!, BacklogItemState.InProgress, this.token);
        (await ReadAsync())!.State.ShouldBe(BacklogItemState.InProgress);
        if (type.HasLabels())
        {
            await tracker.ChangeLabelsAsync(item.ExternalId!, ["wave-1", "by-agents"], [], this.token);
            await tracker.ChangeLabelsAsync(item.ExternalId!, ["wave-2"], ["wave-1", "not-there"], this.token);
            (await ReadAsync())!.Labels.Except([BacklogItemStateMapping.InProgressLabel]).Order().ShouldBe(["by-agents", "wave-2"]);
        }

        await tracker.SetStateAsync(item.ExternalId!, BacklogItemState.Open, this.token);
        (await ReadAsync())!.State.ShouldBe(BacklogItemState.Open);
        await tracker.SetStateAsync(item.ExternalId!, BacklogItemState.Done, this.token);
        (await ReadAsync()).ShouldBeNull();

        backlog.TokenEnvVar = "AFC_TEST_WRONG_TOKEN";
        Environment.SetEnvironmentVariable("AFC_TEST_WRONG_TOKEN", "wrong");
        (await source.GetItemsAsync(backlog, this.token)).State.ShouldStartWith("http_40");
    }

    [Theory]
    [InlineData(ConnectionKind.Gitea, "GITEA", "ada/web", "ada")]
    [InlineData(ConnectionKind.Gitea, "FORGEJO", "ada/web", "ada")]
    [InlineData(ConnectionKind.Redmine, "REDMINE", "shop", "admin")]
    [InlineData(ConnectionKind.OpenProject, "OPENPROJECT", "shop", null)]
    [InlineData(ConnectionKind.YouTrack, "YOUTRACK", "SHOP", null)]
    public async Task AnAccount_TellsWhatItReaches(ConnectionKind kind, string server, string name, string? account)
    {
        var connection = new Connection { Kind = kind, Address = Address(server), CredentialEnvVar = $"AFC_TEST_{server}_TOKEN" };
        var content = (await new ConnectionContents(this.clients).ReadAsync(connection, this.token))!;
        (content.Problem, content.IsComplete).ShouldBe((null, true));
        content.Account.ShouldBe(account ?? content.Account.ShouldNotBeNull());
        content.Places.Single(p => p.Name == name).HasTickets.ShouldBeTrue();
    }

    [Theory]
    [InlineData("GITEA")]
    [InlineData("FORGEJO")]
    public async Task APullRequest_IsOpenedReviewedAndMerged(string server)
    {
        var (address, variable) = (Address(server), $"AFC_TEST_{server}_TOKEN");
        var connections = Substitute.For<IConnectionStore>();
        connections.ListAsync(Arg.Any<CancellationToken>()).Returns([new Connection { Kind = ConnectionKind.Gitea, Address = address }]);
        var hosts = new PullRequests(this.clients, Options.Create(new PullRequestOptions()), connections);
        var directory = Directory.CreateTempSubdirectory("afc-real-").FullName;
        try
        {
            var branch = "agentflow/" + Guid.NewGuid().ToString("N")[..8];
            Git(directory, "clone", "-q", $"{address}/ada/web.git", ".");
            Git(directory, "checkout", "-q", "-b", branch);
            this.changed = branch.Split('/')[1];
            await File.WriteAllTextAsync(Path.Combine(directory, this.changed), "x", this.token);
            Git(directory, "add", ".");
            Git(directory, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "a change");
            var commit = Git(directory, "rev-parse", "HEAD").Trim();
            var repository = new RunRepository(Guid.NewGuid(), directory, "main", variable);
            var tree = new RunWorktree(directory, branch, commit, "main");

            var pull = await hosts.OpenAsync(repository, tree, "A change", "Why", this.token);
            (await hosts.OpenAsync(repository, tree, "A change", "Why", this.token)).ShouldBe(pull);
            pull.Url.ShouldStartWith(address);
            (await hosts.ChecksAsync(repository, pull, commit, this.token)).State.ShouldBe(CheckState.None);

            var api = $"{address}/api/v1/repos/ada/web";
            await this.PostAsync(variable, $"{api}/statuses/{commit}", new { state = "failure", context = "lint" });
            (await hosts.ChecksAsync(repository, pull, commit, this.token)).State.ShouldBe(CheckState.Failed);
            await this.PostAsync(variable, $"{api}/statuses/{commit}", new { state = "success", context = "lint" });
            (await hosts.ChecksAsync(repository, pull, commit, this.token)).State.ShouldBe(CheckState.Passed);

            // "mia" may write, "guest" may not.
            await this.ReviewAsync(server, "guest", pull, commit, "APPROVED");
            (await hosts.ReviewAsync(repository, pull, commit, this.token)).State.ShouldBe(ReviewState.Waiting);
            await this.ReviewAsync(server, "mia", pull, commit, "REQUEST_CHANGES");
            var asked = await hosts.ReviewAsync(repository, pull, commit, this.token);
            asked.State.ShouldBe(ReviewState.ChangesRequested);
            asked.Comments.Select(c => c.Text).ShouldBe(["Look again", "Rename"]);
            asked.Comments[1].Place.ShouldStartWith(this.changed);
            await this.ReviewAsync(server, "mia", pull, commit, "APPROVED");
            (await hosts.ReviewAsync(repository, pull, commit, this.token)).State.ShouldBe(ReviewState.Approved);
            (await hosts.ReviewAsync(repository, pull, new string('0', 40), this.token)).State.ShouldBe(ReviewState.Waiting);

            await Should.ThrowAsync<InvalidOperationException>(() => hosts.MergeAsync(repository, pull, new string('0', 40), this.token));
            await hosts.MergeAsync(repository, pull, commit, this.token);
            (await hosts.ReviewAsync(repository, pull, commit, this.token)).State.ShouldBe(ReviewState.Merged);

            var run = await hosts.StartAsync(repository, "deploy.yml", "main", new Dictionary<string, string> { ["stage"] = "test" }, this.token);
            run.Url.ShouldStartWith($"{address}/ada/web/actions/runs/");
            (await hosts.StateAsync(repository, run, this.token)).ShouldBe(CheckState.Pending); // No runner takes it.
        }
        finally
        {
            OwnFiles.DeleteFolder(directory);
        }
    }

    private static string Address(string server)
    {
        var address = Environment.GetEnvironmentVariable($"AFC_TEST_{server}");
        Assert.SkipWhen(string.IsNullOrEmpty(address), $"No {server}; tools/test-trackers.sh starts one.");
        return address!;
    }

    private static string Git(string directory, params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = directory, RedirectStandardOutput = true })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.ShouldBe(0);
        return output;
    }

    private Task<JsonNode> PostAsync(string variable, string url, object body) =>
        this.PostAsync(h => h.Authorization = new AuthenticationHeaderValue("Bearer", Environment.GetEnvironmentVariable(variable)), url, body);

    private async Task<JsonNode> PostAsync(Action<HttpRequestHeaders> authorize, string url, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        authorize(request.Headers);
        using var response = await new HttpClient().SendAsync(request, this.token);
        var text = await response.Content.ReadAsStringAsync(this.token);
        response.IsSuccessStatusCode.ShouldBeTrue($"{url}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    private Task ReviewAsync(string server, string person, PullRequest pull, string commit, string word) => this.PostAsync(
        h => h.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{person}:Try-12345x"))),
        $"{Address(server)}/api/v1/repos/ada/web/pulls/{pull.Id}/reviews",
        word == "APPROVED" ? new { @event = word, commit_id = commit, body = "Good", comments = Array.Empty<object>() }
            : new { @event = word, commit_id = commit, body = "Look again", comments = new object[] { new { path = this.changed, new_position = 1, body = "Rename" } } });

    private async Task NewTicketAsync(ProjectBacklog backlog, string title)
    {
        void Authorize(HttpRequestHeaders headers) => TrackerToken.Authorize(backlog.SourceType, headers, TrackerToken.Of(backlog)!);
        var server = backlog.BaseUrl;
        switch (backlog.SourceType)
        {
            case BacklogSourceType.Gitea:
                await this.PostAsync(Authorize, $"{server}/api/v1/repos/{backlog.ProjectKey}/issues", new { title, body = "text" });
                break;
            case BacklogSourceType.Redmine:
                await this.PostAsync(Authorize, $"{server}/issues.json", new { issue = new { project_id = "shop", subject = title, description = "text", tracker_id = 1, priority_id = 2 } });
                break;
            case BacklogSourceType.OpenProject:
                await this.PostAsync(Authorize, $"{server}/api/v3/projects/shop/work_packages", new { subject = title, description = new { raw = "text" } });
                break;
            default:
                using (var client = new HttpClient())
                {
                    Authorize(client.DefaultRequestHeaders);
                    var project = (await client.GetFromJsonAsync<JsonNode>($"{server}/api/admin/projects/SHOP?fields=id", this.token))!["id"]!.ToString();
                    await this.PostAsync(Authorize, $"{server}/api/issues", new { project = new { id = project }, summary = title, description = "text" });
                }

                break;
        }
    }
}
