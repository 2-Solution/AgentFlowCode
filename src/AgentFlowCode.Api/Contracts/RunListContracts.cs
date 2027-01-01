namespace AgentFlowCode.Api.Contracts;

/// <param name="Found">How many the filter finds; <paramref name="Runs"/> is a part of them.</param>
/// <param name="All">How many there are without the filter.</param>
/// <param name="States">How many are in each state.</param>
public sealed record RunListDto(
    IReadOnlyList<RunListItemDto> Runs, int Found, int All, IReadOnlyDictionary<string, int> States, IReadOnlyList<string> Projects, IReadOnlyList<string> Workflows);

/// <param name="Item">Key of the ticket it works on.</param>
/// <param name="Number">Which run of the same task this is.</param>
public sealed record RunListItemDto(
    Guid RunId, Guid TaskId, string Title, string? Item, string? Project, string Workflow, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, int Number, int Of, TaskRunDto Run);
