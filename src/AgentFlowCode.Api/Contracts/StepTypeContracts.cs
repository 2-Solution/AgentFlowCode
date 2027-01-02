namespace AgentFlowCode.Api.Contracts;

public sealed record StepTypeVersionDto(int Number, string Yaml, DateTimeOffset CreatedAt, string? CreatedBy);

public sealed record StepTypeUseDto(Guid WorkflowId, string Workflow, int Version);

/// <param name="ProjectId">The project it is for; null for all.</param>
/// <param name="Versions">The newest first.</param>
public sealed record StepTypeDto(string Key, Guid? ProjectId, IReadOnlyList<StepTypeVersionDto> Versions, IReadOnlyList<StepTypeUseDto> UsedBy);

public sealed record StepTypesResponse(IReadOnlyList<StepTypeDto> Types, bool MayChange);

/// <param name="BasedOn">The version the change began with; 0 for a new type.</param>
public sealed record SaveStepTypeRequest(string? Yaml, Guid? ProjectId, int BasedOn);

public sealed record TryStepTypeRequest(string? Yaml, Dictionary<string, string>? With, Guid ProjectId, Guid RepositoryId);

public sealed record StepTrialDto(bool Passed, string Output, IReadOnlyDictionary<string, string> Results, string Changes);
