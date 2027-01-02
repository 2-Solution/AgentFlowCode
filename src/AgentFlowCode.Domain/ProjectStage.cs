namespace AgentFlowCode.Domain;

/// <summary>An environment of a project, such as test, staging or production (ADR 0043).</summary>
public sealed class ProjectStage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    /// <summary>Steps of a workflow name the stage by this, so one workflow fits several projects.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Position on the way to production, lowest first.</summary>
    public int Order { get; set; }

    /// <summary>The type it shares with stages of other projects (ADR 0063).</summary>
    public Guid? TypeId { get; set; }

    /// <summary>Follows from the type; kept here because the rules ask for it.</summary>
    public StageKind Kind { get; set; } = StageKind.Test;

    public StageReach ReachedBy { get; set; } = StageReach.Address;

    /// <summary>Pipeline file or id, user@host, docker host, kubernetes context/namespace, or the labels of the runner.</summary>
    public string? Target { get; set; }

    public string? DeployCommand { get; set; }

    public string? RollbackCommand { get; set; }

    /// <summary>NAME of the variable with the ssh key or the kubeconfig (ADR 0012).</summary>
    public string? CredentialEnvVar { get; set; }

    /// <summary>The connection it uses (ADR 0055); address and credential above are copies of it.</summary>
    public Guid? ConnectionId { get; set; }

    /// <summary>The device it is on; its addresses move with the one of the device (ADR 0070).</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>Where the application answers.</summary>
    public string? Address { get; set; }

    public string? HealthAddress { get; set; }

    /// <summary>Answers with the commit that runs, as text or as JSON with "version" or "commit".</summary>
    public string? VersionAddress { get; set; }

    /// <summary>A person has to approve before a deployment.</summary>
    public bool NeedsApproval { get; set; }

    /// <summary>Who may approve; empty allows everybody who is signed in.</summary>
    public List<Guid> ApproverIds { get; set; } = [];

    /// <summary>The same commit must have passed the stage before this one.</summary>
    public bool NeedsPreviousStage { get; set; }
}

public enum StageKind
{
    Test,
    Production,
}

/// <summary>How the system gets to a stage.</summary>
public enum StageReach
{
    /// <summary>Only looked at; something else deploys.</summary>
    Address,
    Pipeline,
    Ssh,
    Docker,
    Kubernetes,

    /// <summary>A command on a runner that is where the stage can be reached (ADR 0060).</summary>
    Runner,
}

public enum StageAction
{
    Deploy,
    Rollback,
    Verify,
    EndToEndTest,
    LoadTest,
}

/// <summary>What a run did on a stage.</summary>
public sealed class StageRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StageId { get; set; }

    /// <summary>The run that did it; stays when the run is deleted.</summary>
    public Guid RunId { get; set; }

    public Guid TaskId { get; set; }

    public string TaskTitle { get; set; } = string.Empty;

    public StageAction Action { get; set; }

    public string Commit { get; set; } = string.Empty;

    public bool Succeeded { get; set; }

    public string? Details { get; set; }

    /// <summary>Who approved it, if somebody did.</summary>
    public string? ApprovedBy { get; set; }

    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A kind of stage that all projects share, such as development, test or production (ADR 0063).
/// Projects that talk to each other do so on stages of the same type.</summary>
public sealed class StageType
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Position on the way to production, lowest first.</summary>
    public int Order { get; set; }

    public bool IsProduction { get; set; }

    public StageKind Kind => this.IsProduction ? StageKind.Production : StageKind.Test;
}
