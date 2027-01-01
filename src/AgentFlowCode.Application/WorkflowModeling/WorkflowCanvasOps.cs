namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>Result of a canvas connect operation on the structured spec.</summary>
public sealed record CanvasConnectResult(bool Success, string Message);

/// <summary>
/// Pure model operations behind the workflow canvas (ADR 0002 + canvas mode):
/// every canvas gesture translates into an edit of the <see cref="WorkflowSpec"/>
/// — the one source of truth the structured editor and the YAML writer share.
/// Nothing canvas-specific (positions, selection) is stored here or in YAML.
/// </summary>
public static class WorkflowCanvasOps
{
    /// <summary>Adds a node at the end of the sequence and returns it.</summary>
    public static WorkflowNodeSpec AddNode(WorkflowSpec spec)
    {
        var baseId = $"node-{spec.Nodes.Count + 1}";
        var id = UniqueId(spec, baseId);
        var node = new WorkflowNodeSpec(id, id, id, "implementer", "stub", null, null);
        spec.Nodes = [.. spec.Nodes, node];
        return node;
    }

    /// <summary>Removes a node from the sequence (question loop sources vanish with it).</summary>
    public static bool RemoveNode(WorkflowSpec spec, string nodeId)
    {
        var index = IndexOf(spec, nodeId);
        if (index < 0)
        {
            return false;
        }

        var nodes = new List<WorkflowNodeSpec>(spec.Nodes);
        nodes.RemoveAt(index);
        spec.Nodes = nodes;
        return true;
    }

    /// <summary>
    /// Connects <paramref name="fromId"/> to <paramref name="toId"/> on the canvas.
    /// Because sequential edges are the node order (ADR 0002), a forward
    /// connection moves the target to directly follow the source; a connection
    /// back to an earlier node becomes a question loop on the source; a
    /// self-loop is rejected; an existing direct succession is a no-op.
    /// </summary>
    public static CanvasConnectResult Connect(WorkflowSpec spec, string fromId, string toId)
    {
        if (string.Equals(fromId, toId, StringComparison.OrdinalIgnoreCase))
        {
            return new CanvasConnectResult(false, "A node cannot connect to itself (self-loops are not valid).");
        }

        var fromIndex = IndexOf(spec, fromId);
        var toIndex = IndexOf(spec, toId);
        if (fromIndex < 0 || toIndex < 0)
        {
            return new CanvasConnectResult(false, "Unknown node on the canvas.");
        }

        if (toIndex == fromIndex + 1)
        {
            return new CanvasConnectResult(true, $"{toId} already follows {fromId}.");
        }

        if (toIndex < fromIndex)
        {
            var source = spec.Nodes[fromIndex];
            if (source.Question is null)
            {
                return new CanvasConnectResult(
                    false,
                    $"{fromId} has no question — a back edge is a review loop and needs a question. Add a question to {fromId} first.");
            }

            var loopChoice = source.Question.LoopChoice ?? source.Question.Choices.FirstOrDefault() ?? "retry";
            ReplaceNode(spec, fromIndex, source with
            {
                Question = source.Question with { LoopChoice = loopChoice, LoopTarget = toId },
            });
            return new CanvasConnectResult(true, $"Review loop: {fromId} loops back to {toId} on choice '{loopChoice}'.");
        }

        // Forward skip: move the target to directly follow the source.
        var nodes = new List<WorkflowNodeSpec>(spec.Nodes);
        var target = nodes[toIndex];
        nodes.RemoveAt(toIndex);
        nodes.Insert(fromIndex + 1, target);
        spec.Nodes = nodes;

        // The reorder can break loop invariants (a loop target must always sit
        // before its source): drop every loop that now points forward and say so.
        var droppedLoops = new List<string>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var question = node.Question;
            if (question?.LoopTarget is null)
            {
                continue;
            }

            var targetIndex = IndexOf(spec, question.LoopTarget);
            if (targetIndex < 0 || targetIndex >= i)
            {
                droppedLoops.Add($"{node.Id}→{question.LoopTarget}");
                nodes[i] = node with
                {
                    Question = question with { LoopChoice = null, LoopTarget = null },
                };
            }
        }

        if (droppedLoops.Count > 0)
        {
            spec.Nodes = nodes;
            return new CanvasConnectResult(
                true,
                $"{toId} now follows {fromId}. Review loop(s) {string.Join(", ", droppedLoops)} removed — their target no longer lies before the source.");
        }

        return new CanvasConnectResult(true, $"{toId} now follows {fromId}.");
    }

    /// <summary>Removes the loop edge that starts at <paramref name="fromId"/> (sequential edges are the node order and cannot be deleted).</summary>
    public static bool ClearLoop(WorkflowSpec spec, string fromId)
    {
        var index = IndexOf(spec, fromId);
        if (index < 0)
        {
            return false;
        }

        var source = spec.Nodes[index];
        if (source.Question?.LoopTarget is null)
        {
            return false;
        }

        ReplaceNode(spec, index, source with
        {
            Question = source.Question with { LoopChoice = null, LoopTarget = null },
        });
        return true;
    }

    private static void ReplaceNode(WorkflowSpec spec, int index, WorkflowNodeSpec node) =>
        spec.Nodes = [.. spec.Nodes.Take(index), node, .. spec.Nodes.Skip(index + 1)];

    private static int IndexOf(WorkflowSpec spec, string nodeId)
    {
        for (var i = 0; i < spec.Nodes.Count; i++)
        {
            if (string.Equals(spec.Nodes[i].Id, nodeId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string UniqueId(WorkflowSpec spec, string baseId)
    {
        if (spec.Nodes.All(n => !string.Equals(n.Id, baseId, StringComparison.OrdinalIgnoreCase)))
        {
            return baseId;
        }

        var suffix = 2;
        while (spec.Nodes.Any(n => string.Equals(n.Id, $"{baseId}-{suffix}", StringComparison.OrdinalIgnoreCase)))
        {
            suffix++;
        }

        return $"{baseId}-{suffix}";
    }
}
