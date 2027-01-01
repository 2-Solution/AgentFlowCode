namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Http.Headers;
using AgentFlowCode.Application.Execution;

/// <summary>A git server, or a repository on this server, without pull requests (ADR 0058).</summary>
public sealed partial class PullRequests
{
    private sealed partial class PlainHost(HttpClient http, Func<GitRemote> remote) : CodeHost(http, string.Empty, null, string.Empty)
    {
        public override GitRemote Remote() => remote();

        protected override void Authorize(HttpRequestHeaders headers) => throw new NotSupportedException();

        public override Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken) =>
            Task.FromResult(new PullRequest(branch, branch) { IsBranch = true });

        public override Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            Task.FromResult(new CheckReport(CheckState.None, string.Empty));

        public override Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("This repository has no pull requests a person could review; ask for an approval in the workflow instead.");

        public override Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("This repository has no pipelines; reach the stage by a command instead.");

        public override Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <summary>Merges apart from every worktree, and pushes only when the branch still stands where it was merged.</summary>
        public override async Task MergeAsync(PullRequest pullRequest, string baseBranch, string commit, CancellationToken cancellationToken)
        {
            using var place = this.Remote();
            var directory = Directory.CreateTempSubdirectory("afc-merge-").FullName;
            try
            {
                Task<string> Git(params string[] arguments) => CodingAgents.GitAsync(directory, place.Variables, cancellationToken, arguments);
                await Git("init", "-q", "--bare");
                await Git("fetch", "-q", "--no-tags", "--", place.Url, $"+refs/heads/{baseBranch}:refs/heads/base", $"+refs/heads/{pullRequest.Id}:refs/heads/work");
                var (onto, work) = ((await Git("rev-parse", "refs/heads/base")).Trim(), (await Git("rev-parse", "refs/heads/work")).Trim());
                if (work != commit)
                {
                    throw new InvalidOperationException($"Merge refused: '{pullRequest.Id}' stands at {work[..10]}, not at the checked commit.");
                }

                if ((await Git("merge-base", onto, work)).Trim() == work)
                {
                    return; // Merged already, before a restart.
                }

                string tree;
                try
                {
                    tree = (await Git("merge-tree", "--write-tree", onto, work)).Split('\n')[0];
                }
                catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException($"'{pullRequest.Id}' collides with '{baseBranch}', which has moved on. Merge it by hand or run the task again.");
                }

                var merged = (await Git("-c", "user.name=AgentFlowCode", "-c", "user.email=agentflowcode@localhost", "commit-tree", tree, "-p", onto, "-p", work, "-m", $"Merge branch '{pullRequest.Id}'")).Trim();
                await Git("push", "-q", $"--force-with-lease=refs/heads/{baseBranch}:{onto}", "--", place.Url, $"{merged}:refs/heads/{baseBranch}");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
