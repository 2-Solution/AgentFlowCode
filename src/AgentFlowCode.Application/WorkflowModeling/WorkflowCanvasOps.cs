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
        var baseId = $"node-{CountNodes(spec) + 1}";
        var id = UniqueId(spec, baseId);
        var node = new WorkflowNodeSpec(id, id, id, "implementer", "stub", null, null);
        spec.Nodes = [.. spec.Nodes, node];
        return node;
    }

    /// <summary>
    /// Removes a node from the sequence (question loop sources vanish with
    /// it). A branch member is removed from its branch; when a branch runs
    /// empty it is dropped and a fork left with fewer than two branches is
    /// unwrapped (the remaining branch nodes take the fork's place).
    /// </summary>
    public static bool RemoveNode(WorkflowSpec spec, string nodeId)
    {
        var index = IndexOf(spec, nodeId);
        if (index >= 0)
        {
            var nodes = new List<WorkflowNodeSpec>(spec.Nodes);
            nodes.RemoveAt(index);
            spec.Nodes = nodes;
            return true;
        }

        var branchesChanged = false;
        for (var forkIndex = 0; forkIndex < spec.Nodes.Count; forkIndex++)
        {
            var fork = spec.Nodes[forkIndex];
            if (fork.Branches is null)
            {
                continue;
            }

            var branches = fork.Branches
                .Select(branch => (IReadOnlyList<WorkflowNodeSpec>)[.. branch.Where(n => !IdEquals(n.Id, nodeId))])
                .ToList();

            if (branches.Select(b => b.Count).SequenceEqual(fork.Branches.Select(b => b.Count)))
            {
                continue; // nothing removed from this fork
            }

            var kept = branches.Where(branch => branch.Count > 0).ToList();
            if (kept.Count >= 2)
            {
                ReplaceNode(spec, forkIndex, fork with { Branches = kept });
                branchesChanged = true;
            }
            else if (kept.Count == 1)
            {
                // Unwrap: the fork is no longer parallel; the remaining
                // branch nodes continue at its place in the sequence.
                spec.Nodes = [
                    .. spec.Nodes.Take(forkIndex),
                    .. kept[0],
                    .. spec.Nodes.Skip(forkIndex + 1),
                ];
                branchesChanged = true;
            }
            else
            {
                spec.Nodes = [.. spec.Nodes.Take(forkIndex), .. spec.Nodes.Skip(forkIndex + 1)];
                branchesChanged = true;
            }
        }

        return branchesChanged;
    }

    /// <summary>
    /// Connects <paramref name="fromId"/> to <paramref name="toId"/> on the canvas.
    /// Because sequential edges are the node order (ADR 0002), a forward
    /// connection moves the target to directly follow the source; a connection
    /// back to an earlier node becomes a question loop on the source; a
    /// self-loop is rejected; an existing direct succession is a no-op.
    /// Connections touching a parallel branch member are rejected — branches
    /// are edited in the YAML, not by cross-branch gestures (ADR 0017).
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
            if (BelongsToBranch(spec, fromId) || BelongsToBranch(spec, toId))
            {
                return new CanvasConnectResult(
                    false,
                    "Connections inside a parallel branch are not supported on the canvas; edit the branch in the YAML.");
            }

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
            if (targetIndex < 0 || targetIndex > i)
            {
                // A self-loop (target == source, ADR 0002 amendment) survives
                // every reorder; only loops pointing forward past their source
                // are dropped.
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

    /// <summary>
    /// Removes the loop edge that starts at <paramref name="fromId"/>
    /// (sequential edges are the node order and cannot be deleted). Also
    /// clears loop edges that start inside a parallel branch.
    /// </summary>
    public static bool ClearLoop(WorkflowSpec spec, string fromId)
    {
        var index = IndexOf(spec, fromId);
        if (index < 0)
        {
            for (var forkIndex = 0; forkIndex < spec.Nodes.Count; forkIndex++)
            {
                var fork = spec.Nodes[forkIndex];
                if (fork.Branches is null)
                {
                    continue;
                }

                var updatedBranches = new List<IReadOnlyList<WorkflowNodeSpec>>();
                var changed = false;
                foreach (var branch in fork.Branches)
                {
                    var members = branch.ToList();
                    var memberIndex = members.FindIndex(n => IdEquals(n.Id, fromId));
                    if (memberIndex >= 0 && members[memberIndex].Question?.LoopTarget is not null)
                    {
                        var member = members[memberIndex];
                        members[memberIndex] = member with
                        {
                            Question = member.Question! with { LoopChoice = null, LoopTarget = null },
                        };
                        changed = true;
                    }

                    updatedBranches.Add(members);
                }

                if (changed)
                {
                    ReplaceNode(spec, forkIndex, fork with { Branches = updatedBranches });
                    return true;
                }
            }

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

    /// <summary>Total node count including parallel branch members (used for unique ids).</summary>
    private static int CountNodes(WorkflowSpec spec) =>
        spec.Nodes.Count + spec.Nodes.Sum(n => n.Branches?.Sum(b => b.Count) ?? 0);

    /// <summary>True when the node sits inside a parallel branch instead of the top-level sequence.</summary>
    private static bool BelongsToBranch(WorkflowSpec spec, string nodeId) =>
        spec.Nodes.Any(n => n.Branches?.Any(b => b.Any(m => IdEquals(m.Id, nodeId))) is true);

    private static bool IdEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string UniqueId(WorkflowSpec spec, string baseId)
    {
        if (AllNodes(spec).All(n => !string.Equals(n.Id, baseId, StringComparison.OrdinalIgnoreCase)))
        {
            return baseId;
        }

        var suffix = 2;
        while (AllNodes(spec).Any(n => string.Equals(n.Id, $"{baseId}-{suffix}", StringComparison.OrdinalIgnoreCase)))
        {
            suffix++;
        }

        return $"{baseId}-{suffix}";
    }

    /// <summary>Every node of the spec: the top-level ones plus all parallel branch members.</summary>
    private static IEnumerable<WorkflowNodeSpec> AllNodes(WorkflowSpec spec)
    {
        foreach (var node in spec.Nodes)
        {
            yield return node;
            if (node.Branches is null)
            {
                continue;
            }

            foreach (var member in node.Branches.SelectMany(branch => branch))
            {
                yield return member;
            }
        }
    }
}
