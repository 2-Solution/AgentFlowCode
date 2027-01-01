namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// What a node-card button asks the owning canvas to do (ADR 0027). The
/// widgets raise these through a cascade so the editor canvas can wire them
/// without the library knowing about our components.
/// </summary>
/// <param name="Kind">Which button was clicked.</param>
/// <param name="NodeId">The node whose card carried the button.</param>
/// <param name="StepType">The type to add, for <see cref="CanvasNodeActionKind.AddNext"/>.</param>
public readonly record struct CanvasNodeAction(CanvasNodeActionKind Kind, string NodeId, string? StepType = null);

/// <summary>The node-card buttons (editor canvas only).</summary>
public enum CanvasNodeActionKind
{
    /// <summary>Start a connection from this node.</summary>
    Connect,

    /// <summary>Add a step of a type behind this node.</summary>
    AddNext,

    /// <summary>Remove this node from the spec.</summary>
    Remove,

    /// <summary>Remove the loop edge that starts at this node.</summary>
    ClearLoop,

    /// <summary>Choose an edge; the id is its key.</summary>
    ChooseEdge,
}

/// <summary>
/// Cascade target carrying the editor canvas's node-card actions. The
/// <see cref="AgentFlowCode.Web.Components.Shared.FlowCanvasHost"/> supplies
/// it around the library canvas; the editor widgets consume it for their
/// buttons.
/// </summary>
public sealed class CanvasNodeActions
{
    private readonly Action<CanvasNodeAction> _dispatch;

    public CanvasNodeActions(Action<CanvasNodeAction> dispatch) => _dispatch = dispatch;

    public void Raise(CanvasNodeAction action) => _dispatch(action);
}