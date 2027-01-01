namespace AgentFlowCode.Application.WorkflowDerivation;

/// <summary>
/// Optional LLM refinement pass over the heuristic draft (ADR 0020,
/// user decision: combined derivation). When no inference system is
/// configured the implementation must return null without any network
/// call — the heuristic draft stands alone and the preview degrades
/// gracefully.
/// </summary>
public interface IWorkflowRefiner
{
    /// <summary>
    /// Attempts to refine the draft. Returns null when no inference system
    /// is configured or the refinement failed (invalid output, endpoint
    /// unreachable) — the caller then keeps the heuristic draft.
    /// </summary>
    Task<WorkflowRefinement?> RefineAsync(
        WorkflowModeling.WorkflowSpec draft,
        IReadOnlyList<WorkflowDerivationReportEntry> report,
        CancellationToken cancellationToken = default);
}

/// <summary>A successful refinement: the adjusted spec plus a human-readable note.</summary>
public sealed record WorkflowRefinement(WorkflowModeling.WorkflowSpec Spec, string Note);
