namespace AgentFlowCode.UnitTests.Execution;

using System.Diagnostics;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>Where the code of a run comes from and goes to (ADR 0058).</summary>
public sealed class RepositoryTests : IDisposable
{
    private const string Variable = "AFC_TEST_REPOSITORY_TOKEN";
    private readonly string root = Directory.CreateTempSubdirectory("afc-repo-").FullName;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly IConnectionStore connections = Substitute.For<IConnectionStore>();
    private int asked;

    public RepositoryTests()
    {
        Environment.SetEnvironmentVariable(Variable, "secret-token");
        this.connections.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        Directory.CreateDirectory(this.Work);
        this.Git(this.root, "init", "-q", "--bare", "-b", "trunk", this.Server);
        this.Git(this.root, "clone", "-q", this.Server, this.Work);
        this.Git(this.Work, "checkout", "-q", "-B", "trunk");
        this.Commit("a.txt", "one\n");
        this.Git(this.Work, "push", "-q", "origin", "trunk", "trunk:release/1");
    }

    private string Server => Path.Combine(this.root, "server", "shop.git");

    private string Work => Path.Combine(this.root, "work");

    public static TheoryData<string, bool> Addresses => new()
    {
        { "https://github.com/o/r", true }, { "http://git.lan/r.git", true }, { "ssh://git@server:2222/r.git", true }, { "git@server:o/r.git", true },
        { "shop", false }, { "/srv/shop", false }, { "o/r", false }, { "file:///etc", false }, { "ext::sh -c id", false }, { "-oProxyCommand=id@h:x", false }, { "git@-oProxyCommand=id:x", false }, { "", false },
    };

    [Theory]
    [MemberData(nameof(Addresses))]
    public void Address_IsToldFromAPath(string location, bool isRemote) => GitAddress.IsRemote(location).ShouldBe(isRemote);

    [Theory]
    [InlineData("main", true)]
    [InlineData("release/1.2", true)]
    [InlineData("--upload-pack=id", false)]
    [InlineData("a..b", false)]
    [InlineData("a b", false)]
    [InlineData("refs/*", false)]
    [InlineData("a.lock", false)]
    public void Branch_IsNoOption(string name, bool expected) => GitAddress.IsBranch(name).ShouldBe(expected);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_StartsFromTheServer_AndGoesOnWithoutIt(bool clone)
    {
        var run = this.Elsewhere(null);
        var tree = await this.Agents(clone).OpenWorktreeAsync(run, this.token);
        tree.BaseBranch.ShouldBe("trunk"); // The server says so.
        File.ReadAllText(Path.Combine(tree.Path, "a.txt")).ShouldBe("one\n");

        this.Commit("a.txt", "two\n");
        this.Git(this.Work, "push", "-q", "origin", "trunk");
        this.asked = 0;
        (await this.Agents(clone).OpenWorktreeAsync(run, this.token)).ShouldBe(tree); // After a restart.
        this.asked.ShouldBe(0);

        var next = await this.Agents(clone).OpenWorktreeAsync(this.Elsewhere(null), this.token);
        File.ReadAllText(Path.Combine(next.Path, "a.txt")).ShouldBe("two\n");
        var old = await this.Agents(clone).OpenWorktreeAsync(this.Elsewhere("release/1"), this.token);
        (old.BaseBranch, File.ReadAllText(Path.Combine(old.Path, "a.txt"))).ShouldBe(("release/1", "one\n"));
        (await Should.ThrowAsync<InvalidOperationException>(() => this.Agents(clone).OpenWorktreeAsync(this.Elsewhere("gone"), this.token))).Message.ShouldContain("no branch 'gone'");
    }

    /// <summary>Branches come, move and go, and a run is seen before it pushes (issue #75, ADR 0061).</summary>
    [Fact]
    public async Task Branches_AreThoseOfTheServer_AndOfRunsThatStillWork()
    {
        this.Git(this.Work, "checkout", "-q", "-b", "feature/x");
        this.Commit("x.txt", "x\n");
        this.Git(this.Work, "push", "-q", "origin", "feature/x");
        this.Git(this.Work, "checkout", "-q", "trunk");
        this.Commit("a.txt", "two\n");
        this.Git(this.Work, "push", "-q", "origin", "trunk");
        var run = this.Elsewhere(null);
        var agents = this.Agents(true);
        var tree = await agents.OpenWorktreeAsync(run, this.token);

        var branches = await agents.ListAsync(run, [run.RunId, Guid.NewGuid()], this.token);

        branches.Select(b => b.Name).ShouldBe(["trunk", "feature/x", "release/1", tree.Branch], ignoreOrder: true);
        branches[0].ShouldSatisfyAllConditions(b => b.Name.ShouldBe("trunk"), b => b.IsDefault.ShouldBeTrue());
        branches.Single(b => b.Name == "feature/x").ShouldSatisfyAllConditions(b => (b.Ahead, b.Behind).ShouldBe((1, 1)), b => b.IsPushed.ShouldBeTrue());
        branches.Single(b => b.Name == tree.Branch).ShouldSatisfyAllConditions(b => b.IsPushed.ShouldBeFalse(), b => b.Name.ShouldBe(RepositoryBranch.Of(run.RunId)));

        // Gone at the server, gone here. Another copy of the service asks anew; this one waits some seconds.
        this.Git(this.Work, "push", "-q", "origin", "--delete", "feature/x");
        (await this.Agents(true).ListAsync(run, [], this.token)).Select(b => b.Name).ShouldBe(["trunk", "release/1"]);
    }

    [Fact]
    public async Task WithoutPullRequests_TheSystemPushesAndMerges()
    {
        // The server moved on meanwhile, in another file.
        var (tree, repository, commit) = await this.ChangeAsync("b.txt", "mine\n");
        this.Commit("c.txt", "theirs\n");
        this.Git(this.Work, "push", "-q", "origin", "trunk");
        var hosts = this.Hosts();

        var pull = await hosts.OpenAsync(repository, tree, "T", "B", this.token);
        pull.ShouldBe(new PullRequest(tree.Branch, tree.Branch) { IsBranch = true });
        (await hosts.ChecksAsync(repository, pull, commit, this.token)).State.ShouldBe(CheckState.None);
        await Should.ThrowAsync<InvalidOperationException>(() => hosts.ReviewAsync(repository, pull, commit, this.token));
        (await Should.ThrowAsync<InvalidOperationException>(() => hosts.MergeAsync(repository, pull, new string('0', 40), this.token))).Message.ShouldContain("not at the checked commit");

        await hosts.MergeAsync(repository, pull, commit, this.token);
        await hosts.MergeAsync(repository, pull, commit, this.token); // Done again after a restart.

        this.Git(this.Server, "ls-tree", "--name-only", "trunk").ShouldBe("a.txt\nb.txt\nc.txt\n");
        this.Git(this.Server, "rev-list", "--merges", "--count", "trunk").Trim().ShouldBe("1");
    }

    [Fact]
    public async Task ACollision_IsSaid_AndNothingIsPushed()
    {
        var (tree, repository, commit) = await this.ChangeAsync("a.txt", "mine\n");
        this.Commit("a.txt", "theirs\n");
        this.Git(this.Work, "push", "-q", "origin", "trunk");
        var before = this.Git(this.Server, "rev-parse", "trunk");
        var pull = await this.Hosts().OpenAsync(repository, tree, "T", "B", this.token);

        (await Should.ThrowAsync<InvalidOperationException>(() => this.Hosts().MergeAsync(repository, pull, commit, this.token))).Message.ShouldContain("collides");

        this.Git(this.Server, "rev-parse", "trunk").ShouldBe(before);
    }

    [Theory]
    [InlineData(RepositorySourceType.GitHub, "https://github.com/o/r", "https://github.com/o/r")]
    [InlineData(RepositorySourceType.GitHub, "o/r", "https://github.com/o/r")]
    [InlineData(RepositorySourceType.GitHub, "git@github.com:o/r.git", "https://github.com/o/r.git")]
    [InlineData(RepositorySourceType.AzureDevOps, "org/pro/r", "https://dev.azure.com/org/pro/_git/r")]
    [InlineData(RepositorySourceType.Git, "https://git.example.org/r", "https://git.example.org/r")]
    public async Task OpenCode_IsReadWithoutAToken(RepositorySourceType source, string location, string expected)
    {
        using var remote = await this.Hosts().FindAsync(new RunRepository(Guid.Empty, location, null) { Source = source }, this.token);
        remote.Url.ShouldBe(expected);
        remote.Variables.Values.ShouldNotContain(v => v.Contains("Authorization"));
    }

    [Theory]
    [InlineData(RepositorySourceType.GitLab, "g/r", "https://git.lan/code/g/r.git", "oauth2:secret-token")]
    [InlineData(RepositorySourceType.Git, "https://ada@git.lan/code/r", "https://git.lan/code/r", "ada:secret-token")]
    public async Task Token_TravelsInAHeader_AndFollowsNoRedirect(RepositorySourceType source, string location, string url, string credential)
    {
        var id = Guid.NewGuid();
        this.connections.ListAsync(Arg.Any<CancellationToken>()).Returns([new Connection { Id = id, Kind = Enum.Parse<ConnectionKind>(source.ToString()), Address = "https://git.lan/code" }]);

        using var remote = await this.Hosts().FindAsync(new RunRepository(Guid.Empty, location, null, Variable) { Source = source, ConnectionId = id }, this.token);

        remote.Url.ShouldBe(url);
        remote.Variables.Values.ShouldContain("Authorization: Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(credential)));
        remote.Variables.Values.ShouldContain("http.followRedirects");
    }

    [Fact]
    public async Task Key_IsGoneAfterwards()
    {
        string file;
        using (var remote = await this.Hosts().FindAsync(new RunRepository(Guid.Empty, "git@server:r.git", null, Variable) { Source = RepositorySourceType.Git }, this.token))
        {
            file = Path.Combine(remote.Secrets!, "key");
            File.ReadAllText(file).ShouldBe("secret-token\n");
            if (!OperatingSystem.IsWindows())
            {
                File.GetUnixFileMode(file).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            string.Concat(remote.Variables.Values).ShouldNotContain("secret-token");
        }

        File.Exists(file).ShouldBeFalse();
    }

    [Theory]
    [InlineData("shop.git", null)]
    [InlineData("/shop.git", null)]
    [InlineData("none.git", "unreachable")]
    [InlineData("../work", "unreachable")]
    [InlineData("out", "unreachable")]
    public async Task APath_StaysBelowTheDirectoryForRepositories(string location, string? problem)
    {
        Directory.CreateSymbolicLink(Path.Combine(this.root, "server", "out"), this.Work);
        var reader = new RepositoryReader(this.Hosts(), this.Options());
        (await reader.ProblemAsync(new RunRepository(Guid.Empty, location, null), this.token)).ShouldBe(problem);
    }

    [Fact]
    public async Task Look_TellsAMissingBranch_AndReadsACopyWithoutLinks()
    {
        File.CreateSymbolicLink(Path.Combine(this.Work, "link.md"), "/etc/hostname");
        this.Commit("b.txt", "x");
        this.Git(this.Work, "push", "-q", "origin", "trunk");
        var reader = new RepositoryReader(this.Hosts(), this.Options());
        (await reader.ProblemAsync(new RunRepository(Guid.Empty, "shop.git", "trunk"), this.token)).ShouldBeNull();
        (await reader.ProblemAsync(new RunRepository(Guid.Empty, "shop.git", "gone"), this.token)).ShouldBe("no_branch");

        string directory;
        using (var files = await reader.FilesAsync(new RunRepository(Guid.Empty, "shop.git", null), this.token))
        {
            directory = files.Directory;
            Path.GetFileName(directory).ShouldBe("shop");
            File.ReadAllText(Path.Combine(directory, "link.md")).ShouldBe("/etc/hostname");
        }

        Directory.Exists(directory).ShouldBeFalse();
        Directory.Exists(this.Server).ShouldBeTrue();
    }

    public void Dispose() => OwnFiles.DeleteFolder(this.root);

    private RunRepository Elsewhere(string? branch) => new(Guid.NewGuid(), "https://git.example.org/shop", branch) { Source = RepositorySourceType.Git };

    private IOptions<CodingAgentOptions> Options(bool clone = false) => Microsoft.Extensions.Options.Options.Create(new CodingAgentOptions
    {
        Enabled = true, WorktreeRoot = Path.Combine(this.root, "trees"), HomeRoot = Path.Combine(this.root, "homes"),
        CloneRoot = clone ? Path.Combine(this.root, "clones") : string.Empty, LocalRoot = Path.Combine(this.root, "server"),
    });

    private PullRequests Hosts() => new(Substitute.For<IHttpClientFactory>(), Microsoft.Extensions.Options.Options.Create(new PullRequestOptions()), this.connections, this.Options());

    private CodingAgents Agents(bool clone)
    {
        var remotes = Substitute.For<IGitRemotes>();
        remotes.FindAsync(Arg.Any<RunRepository>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            this.asked++;
            return new GitRemote(this.Server, new Dictionary<string, string>());
        });
        return new CodingAgents(this.Options(clone), NullLogger<CodingAgents>.Instance, null, remotes);
    }

    private async Task<(RunWorktree Tree, RunRepository Repository, string Commit)> ChangeAsync(string file, string text)
    {
        var agents = this.Agents(clone: true);
        var repository = new RunRepository(Guid.NewGuid(), "shop.git", "trunk");
        var tree = await agents.OpenWorktreeAsync(repository, this.token);
        await File.WriteAllTextAsync(Path.Combine(tree.Path, file), text, this.token);
        await agents.CheckpointAsync(tree, "work", this.token);
        return (tree, repository, await agents.HeadAsync(tree, this.token));
    }

    private void Commit(string file, string text)
    {
        File.WriteAllText(Path.Combine(this.Work, file), text);
        this.Git(this.Work, "add", "-A");
        this.Git(this.Work, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", file);
    }

    private string Git(string directory, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = directory, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
        return output;
    }
}
