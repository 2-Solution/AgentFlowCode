namespace AgentFlowCode.Application.WorkflowDerivation;

/// <summary>
/// One line of the derivation report: which repository file produced which
/// proposed workflow action (or was recognized without a mapping). The
/// strength labels the confidence of the heuristic (ADR 0020).
/// </summary>
/// <param name="File">Repository-relative path the signal came from.</param>
/// <param name="Signal">Signal kind (skill, guideline, pipeline-job, docs-structure, ...).</param>
/// <param name="Strength">"strong" (confidently recognizable) or "weak" (structural hint only).</param>
/// <param name="ProposedActionId">Id of the proposed workflow action, if any.</param>
/// <param name="ProposedTitle">Title of the proposed workflow action, if any.</param>
/// <param name="Note">Optional explanation (e.g. why nothing was proposed).</param>
public sealed record WorkflowDerivationReportEntry(
    string File,
    string Signal,
    string Strength,
    string? ProposedActionId,
    string? ProposedTitle,
    string? Note);

/// <summary>
/// Result of the heuristic repository scan: the draft <see cref="WorkflowSpec"/>
/// (round-trips through <see cref="WorkflowModeling.WorkflowYamlParser"/> when it
/// has actions) plus the report of the files that fed it. An empty draft means
/// no recognizable material was found — it must not be adopted.
/// </summary>
public sealed record WorkflowDerivationResult(
    WorkflowModeling.WorkflowSpec Draft,
    IReadOnlyList<WorkflowDerivationReportEntry> Report)
{
    /// <summary>True when the draft has at least one action.</summary>
    public bool HasDraft => this.Draft.Nodes.Count > 0;
}
