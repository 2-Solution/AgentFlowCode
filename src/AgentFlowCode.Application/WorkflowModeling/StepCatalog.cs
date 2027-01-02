namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>A type of step the designer offers.</summary>
/// <param name="Key">Key of the type, and the id of its first step.</param>
/// <param name="Title">Name a person reads.</param>
/// <param name="Hint">What the step does, in one sentence.</param>
/// <param name="Group">Group of the palette.</param>
/// <param name="Next">Types that can sensibly follow, the most likely one first.</param>
public sealed record StepType(string Key, string Title, string Hint, string Group, IReadOnlyList<string> Next);

/// <summary>
/// The types of steps and the order that makes sense (ADR 0037). The designer
/// takes palette, icons and suggestions from here. It is advice: a workflow
/// with another order stays valid.
/// </summary>
public static class StepCatalog
{
    public const string Architect = "architect";
    public const string Approval = "approval";
    public const string Orchestrator = "orchestrator";
    public const string Implementer = "implementer";
    public const string Reviews = "review-fork";
    public const string CodeReview = "code-review";
    public const string SecurityReview = "security-review";
    public const string Consolidate = "consolidate";
    public const string Verification = "final-architect";
    public const string Checks = "checks";
    public const string OpenPullRequest = "open-pull-request";
    public const string AwaitChecks = "await-checks";
    public const string Merge = "merge-pull-request";
    public const string Designer = "designer";
    public const string EndToEnd = "e2e-tests";
    public const string LoadTest = "load-test";
    public const string Triage = "triage";
    public const string ApplyPlan = "apply-plan";
    public const string StartWaves = "start-waves";
    public const string UpdateTicket = "update-ticket";
    public const string Deploy = "deploy";
    public const string VerifyStage = "verify-stage";
    public const string Rollback = "rollback";
    public const string AwaitReview = "await-review";
    public const string Notify = "notify";
    public const string Done = "done";
    public const string Decision = "decision";
    public const string OwnAgent = "own-agent";

    public static readonly IReadOnlyList<StepType> All =
    [
        new(Architect, "Architect", "Works out requirements and plan, and asks if something is unclear.", "Plan", [Approval, Designer, Orchestrator, Implementer]),
        new(Designer, "Design", "Works out the screens; a person approves them, and the implementer builds them.", "Plan", [Approval, Orchestrator, Implementer]),
        new(Orchestrator, "Orchestrator", "Splits the approved plan into work packages.", "Plan", [Implementer]),
        new(Approval, "Approval", "A person approves or sends the work back.", "People",
            [Orchestrator, Implementer, Designer, OpenPullRequest, Merge, Deploy, Done, UpdateTicket]),
        new(Implementer, "Implementer", "Changes the code.", "Build",
            [Checks, EndToEnd, Reviews, CodeReview, SecurityReview, Approval, OpenPullRequest]),
        new(Checks, "Checks", "The system runs build and tests; a failure goes back to the implementer.", "Build",
            [Reviews, EndToEnd, CodeReview, SecurityReview, Verification, Approval, OpenPullRequest, Merge, Done, UpdateTicket]),
        new(EndToEnd, "End-to-end tests", "The system starts the application, or takes a stage, and runs the browser tests.", "Build",
            [Reviews, CodeReview, SecurityReview, LoadTest, Verification, Approval, OpenPullRequest, Merge, Deploy, Done]),
        new(LoadTest, "Load test", "The system puts load on a test stage; response time and error rate decide.", "Build",
            [Reviews, Verification, Approval, OpenPullRequest, Merge, Deploy, Done]),
        new(Reviews, "Parallel reviews", "Code review and security review at the same time.", "Review", [Consolidate]),
        new(CodeReview, "Code review", "Looks for defects in the change.", "Review", [Consolidate, SecurityReview, Verification, Approval, OpenPullRequest, Done]),
        new(SecurityReview, "Security review", "Looks for security problems in the change.", "Review", [Consolidate, CodeReview, Verification, Approval, OpenPullRequest, Done]),
        new(Consolidate, "Consolidate findings", "Sends blocking findings back to the implementer, else goes on.", "Review",
            [Verification, Checks, Approval, OpenPullRequest, Done]),
        new(Verification, "Final verification", "The architect compares the result with the plan.", "Review", [Approval, OpenPullRequest, Merge, Done]),
        new(OpenPullRequest, "Open pull request", "The system pushes the branch and opens a pull request.", "Deliver", [AwaitChecks, AwaitReview, Approval, Merge, Deploy, Done, UpdateTicket]),
        new(AwaitChecks, "Wait for checks", "The system waits for the checks of the code host.", "Deliver", [AwaitReview, Approval, Merge, Deploy, Done, UpdateTicket]),
        new(AwaitReview, "Wait for review", "A person reviews the pull request; what they ask for goes back to the implementer.", "People", [AwaitChecks, Merge, Deploy, Done, UpdateTicket]),
        new(Merge, "Merge pull request", "The system merges what passed its checks.", "Deliver", [Deploy, Done, UpdateTicket]),
        new(Deploy, "Release to a stage", "The system brings the commit to a stage of the project; its rules hold.", "Deliver", [VerifyStage, Done]),
        new(VerifyStage, "Verify stage", "The system waits until the stage answers and runs the commit.", "Deliver", [EndToEnd, LoadTest, Approval, Deploy, Merge, Rollback, Done, UpdateTicket]),
        new(Rollback, "Roll back", "The system brings back the last commit that passed the stage.", "Deliver", [Done]),
        new(Decision, "Decision", "Picks the way on by facts: type, label, answer, findings or changed files.", "Flow",
            [Architect, Orchestrator, Implementer, Checks, Reviews, CodeReview, SecurityReview, Approval, OpenPullRequest, Merge, Done]),
        new(OwnAgent, "Own agent", "An agent with the duties you write.", "Build",
            [Implementer, Checks, Reviews, CodeReview, SecurityReview, Approval, OpenPullRequest, Done]),
        new(Triage, "Triage", "An agent orders the backlog and proposes waves, dependencies and who does what.", "Backlog", [Approval, ApplyPlan]),
        new(ApplyPlan, "Apply plan", "The system writes the approved plan into the backlog.", "Backlog", [StartWaves, Done]),
        new(StartWaves, "Work off waves", "The system starts the items of a wave, waits for them, and goes on with the next wave.", "Backlog", [Approval, Done]),
        new(UpdateTicket, "Update ticket", "The system sets the state of the ticket and comments plan, result and pull request.", "Deliver",
            [Orchestrator, Implementer, Checks, AwaitChecks, Approval, Merge, Deploy, Done]),
        new(Notify, "Notify", "The system tells people something, for example in a chat.", "People", [Approval, Merge, Deploy, Done]),
        new(Done, "Done", "A person confirms the result; the run ends.", "People", []),
    ];

    public const string DefaultBrowserTests = "npx playwright test --output=\"$RESULTS_DIR/files\"";

    /// <summary>A workflow begins with one of these.</summary>
    private static readonly string[] First = [Triage, Architect, Designer, Implementer, Decision, OwnAgent];

    /// <summary>Begin of the key of a step type somebody made (ADR 0066).</summary>
    public const string OwnPrefix = "own:";

    public static StepType Own(string uses, string title, string hint = "") => new(
        OwnPrefix + uses, title, hint, StepDefinition.Group, [Implementer, Checks, Reviews, CodeReview, SecurityReview, Approval, OpenPullRequest, Merge, Deploy, Done, UpdateTicket]);

    public static StepType Get(string key) => All.First(t => t.Key == key);

    /// <summary>The type of a step; null for a role the catalog does not know.</summary>
    public static StepType? TypeOf(WorkflowNodeSpec node)
    {
        if (node.Branches is not null)
        {
            return Get(Reviews);
        }

        if (node.System?.Uses is { } uses)
        {
            return Own(uses, node.Title);
        }

        if (node.Instructions is not null)
        {
            return Get(OwnAgent);
        }

        var key = node.System?.Operation switch
        {
            SystemOperation.Checks => Checks,
            SystemOperation.OpenPullRequest => OpenPullRequest,
            SystemOperation.AwaitChecks => AwaitChecks,
            SystemOperation.MergePullRequest => Merge,
            SystemOperation.AwaitReview => AwaitReview,
            SystemOperation.Notify => Notify,
            SystemOperation.EndToEndTests => EndToEnd,
            SystemOperation.LoadTest => LoadTest,
            SystemOperation.ApplyPlan => ApplyPlan,
            SystemOperation.StartWaves => StartWaves,
            SystemOperation.UpdateTicket => UpdateTicket,
            SystemOperation.Deploy => Deploy,
            SystemOperation.VerifyStage => VerifyStage,
            SystemOperation.Rollback => Rollback,
            _ => node.Role.Trim().ToLowerInvariant() switch
            {
                // The architect has two jobs; without a question of its own it verifies.
                "architect" when node.Question is null && !node.Id.StartsWith(Architect, StringComparison.OrdinalIgnoreCase) => Verification,
                "architect" => Architect,
                "approval" => Approval,
                "orchestrator" => Orchestrator,
                "triage" => Triage,
                "designer" => Designer,
                "implementer" => Implementer,
                "code-reviewer" or "reviewer" => CodeReview,
                "security-reviewer" => SecurityReview,
                "consolidate" or "consolidator" => Consolidate,
                "terminal" => Done,
                WorkflowNodeSpec.DecisionRole => Decision,
                _ => null,
            },
        };
        return key is null ? null : Get(key);
    }

    /// <summary>
    /// The types to offer right behind a step; null asks for the first step.
    /// Types that also fit what comes next are first.
    /// </summary>
    public static IReadOnlyList<StepType> NextFor(WorkflowSpec spec, string? afterId)
    {
        var index = afterId is null ? -1 : IndexOf(spec, afterId);
        if (afterId is not null && index < 0)
        {
            return []; // Inside a parallel block; its branches are edited as YAML.
        }

        var current = index < 0 ? null : TypeOf(spec.Nodes[index]);
        var allowed = afterId is null ? [.. First.Select(Get)]
            : current is null ? All.ToList()
            : [.. current.Next.Select(Get), .. current.Key is Done or Decision ? [] : new[] { Get(Notify), Get(Decision) }.Where(t => !current.Next.Contains(t.Key) && t.Key != current.Key)];
        allowed.RemoveAll(t => !Possible(spec, index, t));
        var following = index + 1 < spec.Nodes.Count ? TypeOf(spec.Nodes[index + 1]) : null;
        return following is null
            ? allowed
            : [.. allowed.Where(t => t.Next.Contains(following.Key) && t.Key != Decision), .. allowed.Where(t => !t.Next.Contains(following.Key) && t.Key is not (Done or Decision)), .. allowed.Where(t => t.Key == Decision)];
    }

    /// <summary>Steps in an order that makes little sense, as sentences for a person.</summary>
    public static IReadOnlyList<string> Unusual(WorkflowSpec spec)
    {
        var found = new List<string>();
        for (var i = 1; i < spec.Nodes.Count; i++)
        {
            if (TypeOf(spec.Nodes[i - 1]) is { } before && TypeOf(spec.Nodes[i]) is { } after && !before.Next.Contains(after.Key) && after.Key is not (Decision or UpdateTicket or Notify) && before.Key != Notify && after.Group != StepDefinition.Group && spec.Nodes[i - 1].Flow.Next is null)
            {
                found.Add($"{after.Title} ({spec.Nodes[i].Id}) usually does not follow {before.Title} ({spec.Nodes[i - 1].Id}).");
            }
        }

        return found;
    }

    /// <summary>Inserts a step of a type behind another one (null: at the start) and returns it.</summary>
    public static WorkflowNodeSpec Insert(WorkflowSpec spec, string key, string? afterId) => Insert(spec, key, afterId, at => Create(spec, key, at));

    /// <summary>Inserts a step of a type somebody made.</summary>
    public static WorkflowNodeSpec Insert(WorkflowSpec spec, StepDefinition type, int version, string? afterId)
    {
        var uses = new StepUse(type.Id, version).ToString();
        var harness = spec.Nodes.LastOrDefault(n => n.System is null && n.Branches is null && n.Harness is not ("stub" or "system" or "openai-compatible"))?.Harness ?? "claude";
        return Insert(spec, OwnPrefix + uses, afterId, _ => new WorkflowNodeSpec(WorkflowCanvasOps.UniqueId(spec, type.Id), type.Title, SystemOperation.Own, type.IsAgent ? "assistant" : "system", type.IsAgent ? harness : "system", null, null)
        {
            System = new SystemSpec(SystemOperation.Own, [], null, 3) { Uses = uses, Harness = type.IsAgent ? harness : null },
        });
    }

    private static WorkflowNodeSpec Insert(WorkflowSpec spec, string key, string? afterId, Func<int, WorkflowNodeSpec> create)
    {
        var at = afterId is null ? 0 : IndexOf(spec, afterId) + 1;
        if (at == 0 && afterId is not null)
        {
            at = spec.Nodes.Count;
        }

        var node = create(at);
        if (at > 0 && spec.Nodes[at - 1] is { Flow.Next: { } next } before)
        {
            // The new step takes over where the one before it went.
            node.Flow = node.Flow with { Next = next };
            before.Flow = before.Flow with { Next = null };
        }

        if (key == Rollback && at > 0 && spec.Nodes[at - 1] is { System.Operation: SystemOperation.VerifyStage } verify)
        {
            // Only a stage that is not in order is rolled back.
            verify.System = verify.System with { OnFailure = node.Id };
            verify.Flow = verify.Flow with { Next = node.Flow.Next ?? spec.Nodes.Skip(at).FirstOrDefault()?.Id ?? StepFlow.End };
            node.Flow = node.Flow with { Next = StepFlow.End };
        }

        spec.Nodes = [.. spec.Nodes.Take(at), node, .. spec.Nodes.Skip(at)];
        return node;
    }

    /// <summary>Waiting for or merging a pull request needs one; findings need a step to go back to.</summary>
    private static bool Possible(WorkflowSpec spec, int index, StepType type)
    {
        var before = spec.Nodes.Take(index + 1).Select(n => TypeOf(n)?.Key).ToList();
        var forBacklog = type.Group == "Backlog";
        if (type.Key is not (Approval or Decision or Notify or Done) && forBacklog != (spec.TriggerKind == WorkflowSpec.OnBacklog))
        {
            return false;
        }

        return type.Key switch
        {
            ApplyPlan => before.Contains(Triage) && !before.Contains(ApplyPlan),
            StartWaves => !before.Contains(StartWaves),
            AwaitChecks or AwaitReview or Merge => before.Contains(OpenPullRequest),
            VerifyStage or Rollback or LoadTest => before.Contains(Deploy),
            OpenPullRequest => !before.Contains(OpenPullRequest) && before.Contains(Implementer),
            Consolidate => before.Contains(Implementer),
            _ => true,
        };
    }

    private static WorkflowNodeSpec Create(WorkflowSpec spec, string key, int at)
    {
        var type = Get(key);
        var id = WorkflowCanvasOps.UniqueId(spec, key);
        var harness = spec.Nodes.LastOrDefault(n => n.System is null && n.Branches is null)?.Harness ?? "stub";
        string? Earlier(params string[] keys) => spec.Nodes.Take(at).LastOrDefault(n => TypeOf(n) is { } t && keys.Contains(t.Key))?.Id;
        WorkflowNodeSpec Agent(string stepId, string title, string role, QuestionNodeSpec? question = null) =>
            new(stepId, title, role, role, harness, null, question);
        WorkflowNodeSpec System(string operation, string? onFailure = null, string? stage = null) =>
            new(id, type.Title, operation, "system", "system", null, null) { System = new SystemSpec(operation, [], onFailure, 3) { Stage = stage } };

        WorkflowNodeSpec Tests(SystemSpec system) => System(system.Operation) with { System = system };

        // The stage of the deployment before; another deployment goes on to the next one.
        var stage = spec.Nodes.Take(at).LastOrDefault(n => n.System?.Stage is not null)?.System!.Stage;

        return key switch
        {
            Architect => Agent(id, type.Title, "architect", new QuestionNodeSpec(
                "The Architect has an open question; see its output. What should it know?", [], string.Empty, "ask", null, null, 1)
            {
                AgentChoices = true,
                AllowFreeText = true,
            }),
            Approval => Earlier(Implementer, Designer, Triage, Architect) is { } target
                ? Agent(id, type.Title, "approval", new QuestionNodeSpec(
                    "Approve the result, or say what should change?", ["approve", "revise"], "approve", "ask", "revise", target, 3) { LoopFeedback = true })
                : Agent(id, type.Title, "approval", new QuestionNodeSpec("Approve the result?", ["approve"], "approve", "ask", null, null, 1)),
            Reviews => new WorkflowNodeSpec(id, type.Title, string.Empty, "parallel", "parallel", null, null)
            {
                Branches =
                [
                    [Agent(WorkflowCanvasOps.UniqueId(spec, CodeReview), Get(CodeReview).Title, "code-reviewer")],
                    [Agent(WorkflowCanvasOps.UniqueId(spec, SecurityReview), Get(SecurityReview).Title, "security-reviewer")],
                ],
            },
            CodeReview => Agent(id, type.Title, "code-reviewer"),
            SecurityReview => Agent(id, type.Title, "security-reviewer"),
            Consolidate => Agent(id, type.Title, "consolidate", Earlier(Implementer) is { } implementer
                ? new QuestionNodeSpec(
                    "Fix them in another round or accept the result as it is?", ["fix", "accept"], "accept", "ask", "fix", implementer, 4) { ByFindings = true }
                : null),
            Verification => Agent(id, type.Title, "architect"),
            Checks => System(SystemOperation.Checks, Earlier(Implementer)),
            OpenPullRequest => System(SystemOperation.OpenPullRequest),
            AwaitChecks => System(SystemOperation.AwaitChecks, Earlier(Implementer)),
            Decision => new WorkflowNodeSpec(id, type.Title, WorkflowNodeSpec.DecisionRole, WorkflowNodeSpec.DecisionRole, "system", null, null)
            {
                Flow = new StepFlow { Cases = [new FlowCase(DecisionSubject.Type, "Bug", spec.Nodes.Skip(at + 1).FirstOrDefault()?.Id ?? StepFlow.End)] },
            },
            OwnAgent => Agent(id, type.Title, "assistant") with { Instructions = "Describe here what this agent has to do and what it must not do." },
            Merge => System(SystemOperation.MergePullRequest),
            AwaitReview => System(SystemOperation.AwaitReview, Earlier(Implementer)),
            Notify => Tests(new SystemSpec(SystemOperation.Notify, [], null, 3) { Channel = "team", Message = "This run needs you." }),
            EndToEnd => Tests(new SystemSpec(SystemOperation.EndToEndTests, [DefaultBrowserTests], Earlier(Implementer), 3)
            {
                Stage = stage, Start = stage is null ? "npm start" : null, Address = stage is null ? "http://127.0.0.1:3000" : null,
            }),
            LoadTest => Tests(new SystemSpec(SystemOperation.LoadTest, [], Earlier(Implementer), 3) { Stage = stage ?? "staging", Load = LoadSpec.Default }),
            ApplyPlan => System(SystemOperation.ApplyPlan),
            StartWaves => Tests(new SystemSpec(SystemOperation.StartWaves, [], null, 3) { Limit = SystemSpec.DefaultLimit }),
            UpdateTicket => Tests(new SystemSpec(SystemOperation.UpdateTicket, [], null, 3) { State = spec.Nodes.Take(at).Any(n => TypeOf(n)?.Key == Merge) ? Domain.BacklogItemState.Done : Domain.BacklogItemState.InProgress }),
            Deploy => System(SystemOperation.Deploy, stage: stage is null ? "staging" : "production"),
            VerifyStage => System(SystemOperation.VerifyStage, stage: stage ?? "staging"),
            Rollback => System(SystemOperation.Rollback, stage: stage ?? "staging"),
            Done => Agent(id, type.Title, "terminal", new QuestionNodeSpec("Confirm the result.", ["approve"], "approve", "ask", null, null, 1)),
            _ => Agent(id, type.Title, key),
        };
    }

    private static int IndexOf(WorkflowSpec spec, string id) =>
        spec.Nodes.Select((n, i) => (n, i)).Where(x => string.Equals(x.n.Id, id, StringComparison.OrdinalIgnoreCase)).Select(x => x.i).FirstOrDefault(-1);
}
