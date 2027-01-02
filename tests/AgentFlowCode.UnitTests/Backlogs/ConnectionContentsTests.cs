namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>What the account of a connection reaches, in the answers of each service (ADR 0055).</summary>
public sealed class ConnectionContentsTests : IDisposable
{
    private const string Variable = "AFC_TEST_CONTENT_TOKEN";
    private readonly Server server = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public ConnectionContentsTests() => Environment.SetEnvironmentVariable(Variable, "secret");

    public void Dispose() => Environment.SetEnvironmentVariable(Variable, null);

    [Fact]
    public async Task GitHub_TellsTheAccount_AndItsRepositoriesPageByPage()
    {
        static string Repository(string name, string more = "") => $$"""{"full_name":"{{name}}","html_url":"https://github.com/{{name}}","has_issues":true,"permissions":{"push":true}{{more}}}""";
        this.server.Answers["/user"] = """{"login":"ada"}""";
        this.server.Answers["/user/repos?sort=pushed&per_page=100&page=1"] = $"[{Repository("ada/web")},{Repository("ada/old", ",\"archived\":true")}]";
        this.server.Answers["/user/repos?sort=pushed&per_page=100&page=2"] = """[{"full_name":"team/docs","html_url":"https://github.com/team/docs","has_issues":false,"permissions":{"push":false}}]""";

        var content = (await this.ReadAsync(ConnectionKind.GitHub, null)).ShouldNotBeNull();

        (content.Account, content.IsComplete, content.Problem).ShouldBe(("ada", true, null));
        content.Places.ShouldBe([new("ada/web", null, "https://github.com/ada/web", true), new("team/docs", null, "https://github.com/team/docs", false, IsReadOnly: true)]);
        this.server.Hosts.ShouldBe(["api.github.com"]);
    }

    [Fact]
    public async Task GitHub_ListsOpenBoards_AndSaysWhichRightIsMissingForTheOthers()
    {
        this.server.Answers["/user"] = """{"login":"ada"}""";
        this.server.Answers["/user/repos?sort=pushed&per_page=100&page=1"] = "[]";
        this.server.Answers["/graphql"] = """{"errors":[{"type":"INSUFFICIENT_SCOPES"}],"data":{"viewer":{"login":"ada","projectsV2":null,"organizations":{"nodes":[null,{"login":"acme","projectsV2":{"nodes":[{"number":4,"title":"Shop","closed":false,"viewerCanUpdate":true},{"number":5,"title":"Old","closed":true}]}}]}}}}""";

        var content = (await this.ReadAsync(ConnectionKind.GitHub, null)).ShouldNotBeNull();

        content.Places.ShouldBe([new("orgs/acme/projects/4", "Shop", null, true)]);
        content.Note.ShouldNotBeNull().ShouldContain("'project'");
    }

    [Fact]
    public async Task ALongList_SaysThatThereIsMore()
    {
        this.server.Answers["/user"] = """{"login":"ada"}""";
        this.server.Default = """[{"full_name":"a/b","html_url":"https://github.com/a/b"}]""";
        (await this.ReadAsync(ConnectionKind.GitHub, null))!.IsComplete.ShouldBeFalse();
    }

    [Theory]
    [InlineData(ConnectionKind.GitLab, "https://git.lan", "/api/v4/user", """{"username":"ada"}""", "/api/v4/projects", """[{"path_with_namespace":"g/web","web_url":"https://git.lan/g/web","permissions":{"project_access":{"access_level":20}}}]""", "ada", "g/web", true)]
    [InlineData(ConnectionKind.Gitea, "https://git.lan", "/api/v1/user", """{"login":"ada"}""", "/api/v1/user/repos", """[{"full_name":"ada/web","html_url":"https://git.lan/ada/web","has_issues":true,"permissions":{"push":true}}]""", "ada", "ada/web", true)]
    [InlineData(ConnectionKind.Bitbucket, "https://bb.lan", "/none", "{}", "/rest/api/latest/repos", """{"values":[{"slug":"web","name":"Web","project":{"key":"SHOP"},"links":{"clone":[{"name":"ssh","href":"ssh://x"},{"name":"http","href":"https://bb.lan/scm/shop/web.git"}]}}]}""", null, "SHOP/web", true)]
    [InlineData(ConnectionKind.Jira, "https://jira.lan", "/rest/api/2/myself", """{"displayName":"Ada"}""", "/rest/api/2/project", """[{"key":"SHOP","name":"Shop"}]""", "Ada", "SHOP", false)]
    [InlineData(ConnectionKind.Linear, null, "/none", "{}", "/graphql", """{"data":{"viewer":{"name":"Ada"},"teams":{"nodes":[{"key":"ENG","name":"Engineering"}],"pageInfo":{"hasNextPage":false}}}}""", "Ada", "ENG", false)]
    [InlineData(ConnectionKind.YouTrack, "https://yt.lan", "/api/users/me", """{"login":"ada"}""", "/api/admin/projects", """[{"shortName":"SHOP","name":"Shop"},{"shortName":"OLD","name":"Old","archived":true}]""", "ada", "SHOP", false)]
    [InlineData(ConnectionKind.OpenProject, "https://op.lan", "/api/v3/users/me", """{"name":"Ada"}""", "/api/v3/projects", """{"total":1,"_embedded":{"elements":[{"identifier":"shop","name":"Shop"}]}}""", "Ada", "shop", false)]
    [InlineData(ConnectionKind.Redmine, "https://rm.lan", "/users/current.json", """{"user":{"login":"ada"}}""", "/projects.json", """{"projects":[{"identifier":"shop","name":"Shop"}]}""", "ada", "shop", false)]
    public async Task EachService_IsReadItsOwnWay(ConnectionKind kind, string? address, string whoPath, string who, string listPath, string list, string? account, string name, bool isCode)
    {
        this.server.Once[listPath] = list;
        this.server.Answers[whoPath] = who;
        this.server.Default = list[0] == '[' ? "[]" : "{}";

        var content = (await this.ReadAsync(kind, address)).ShouldNotBeNull();

        (content.Problem, content.Account, content.IsComplete).ShouldBe((null, account, true));
        var place = content.Places.ShouldHaveSingleItem();
        (place.Name, place.Address is not null, place.IsReadOnly).ShouldBe((name, isCode, kind == ConnectionKind.GitLab));
    }

    [Fact]
    public async Task AzureDevOps_ListsProjectsForTickets_AndRepositoriesForCode()
    {
        this.server.Answers["/acme/_apis/connectionData"] = """{"authenticatedUser":{"providerDisplayName":"Ada"}}""";
        this.server.Once["/acme/_apis/projects"] = """{"value":[{"name":"Shop"}]}""";
        this.server.Once["/acme/_apis/git/repositories"] = """{"value":[{"name":"web","project":{"name":"Shop"},"webUrl":"https://dev.azure.com/acme/Shop/_git/web"},{"name":"off","isDisabled":true,"project":{"name":"Shop"}}]}""";

        var content = (await this.ReadAsync(ConnectionKind.AzureDevOps, "https://dev.azure.com/acme"))!;

        content.Places.ShouldBe([new("acme/Shop", null, null, true), new("acme/Shop/web", null, "https://dev.azure.com/acme/Shop/_git/web", false)]);
        (await this.ReadAsync(ConnectionKind.AzureDevOps, null))!.Problem!.ShouldContain("organization");
    }

    [Fact]
    public async Task BitbucketCloud_GoesThroughItsWorkspaces()
    {
        this.server.Once["/2.0/user/workspaces"] = """{"values":[{"workspace":{"slug":"team"}}]}""";
        this.server.Once["/2.0/repositories/team"] = """{"values":[{"full_name":"team/web","links":{"html":{"href":"https://bitbucket.org/team/web"}}}]}""";
        this.server.Default = "{}";
        (await this.ReadAsync(ConnectionKind.Bitbucket, null))!.Places.ShouldBe([new("team/web", null, "https://bitbucket.org/team/web", false)]);
    }

    [Fact]
    public async Task WhatCannotBeTold_IsSaid()
    {
        (await this.ReadAsync(ConnectionKind.GitHub, null))!.Problem!.ShouldContain("may lack the right"); // It answers 404.
        this.server.Default = "<html>Sign in</html>";
        (await this.ReadAsync(ConnectionKind.Jira, "https://jira.lan"))!.Problem!.ShouldContain("may lack the right");
        (await new ConnectionContents(this.server).ReadAsync(new Connection { Kind = ConnectionKind.GitHub }, this.token))!.Problem!.ShouldContain("Without a token");
        (await this.ReadAsync(ConnectionKind.Ssh, "a@b")).ShouldBeNull();
        (await this.ReadAsync(ConnectionKind.Git, "https://git.lan")).ShouldBeNull();
    }

    private Task<ConnectionContent?> ReadAsync(ConnectionKind kind, string? address) =>
        new ConnectionContents(this.server).ReadAsync(new Connection { Kind = kind, Address = address, CredentialEnvVar = Variable }, this.token);

    /// <summary>Answers by path, with or without the query.</summary>
    private sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, string> Answers { get; } = [];

        /// <summary>A list with one page.</summary>
        public Dictionary<string, string> Once { get; } = [];

        public string? Default { get; set; }

        public HashSet<string> Hosts { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (full, path) = (request.RequestUri!.PathAndQuery, request.RequestUri.AbsolutePath);
            this.Hosts.Add(request.RequestUri.Host);
            var body = this.Answers.GetValueOrDefault(full) ?? this.Answers.GetValueOrDefault(path) ?? (this.Once.Remove(path, out var once) ? once : null) ?? this.Default
                ?? (full.Contains("page=3", StringComparison.Ordinal) ? "[]" : null);
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(body ?? string.Empty, Encoding.UTF8, "application/json") });
        }
    }
}
