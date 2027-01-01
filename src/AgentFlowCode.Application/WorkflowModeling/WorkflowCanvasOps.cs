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
            // What led to the step leads on to its successor; loops to it end.
            MakeExplicit(spec);
            var id = spec.Nodes[index].Id;
            var next = IdEquals(spec.Nodes[index].Flow.Next!, id) ? StepFlow.End : spec.Nodes[index].Flow.Next!;
            string? Onward(string? target) => target is not null && IdEquals(target, id) ? next : target;
            spec.Nodes = [.. spec.Nodes.Where((_, i) => i != index).Select(n => n with
            {
                Flow = n.Flow with
                {
                    Next = Onward(n.Flow.Next),
                    OnFailure = Onward(n.Flow.OnFailure),
                    OnGiveUp = n.System?.OnFailure is { } back && IdEquals(back, id) ? null : Onward(n.Flow.OnGiveUp),
                    Cases = [.. n.Flow.Cases.Select(c => c with { To = Onward(c.To)! })],
                },
                System = n.System is { OnFailure: { } failure } system && IdEquals(failure, id) ? system with { OnFailure = null } : n.System,
                Question = n.Question is { LoopTarget: { } loop } question && IdEquals(loop, id) ? question with { LoopChoice = null, LoopTarget = null, ByFindings = false, LoopFeedback = false } : n.Question,
            })];
            Compact(spec);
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
    /// Connects two steps. To a step the run passes before, it is a loop; to
    /// any other step it is the way on, or a further case of a decision. The
    /// list is put in an order where every connection leads down.
    /// </summary>
    public static CanvasConnectResult Connect(WorkflowSpec spec, string fromId, string toId)
    {
        if (IdEquals(fromId, toId))
        {
            return new CanvasConnectResult(false, "A node cannot connect to itself (self-loops are not valid).");
        }

        // A parallel block goes on as a whole, from whichever branch the line starts.
        var fork = spec.Nodes.FirstOrDefault(n => n.Branches?.Any(b => IdEquals(b[^1].Id, fromId)) is true);
        fromId = fork is not null && !BelongsToBranch(spec, toId) ? fork.Id : fromId;
        var (fromIndex, toIndex) = (IndexOf(spec, fromId), IndexOf(spec, toId));
        if (fromIndex < 0 || toIndex < 0)
        {
            return new CanvasConnectResult(false, BelongsToBranch(spec, fromId) || BelongsToBranch(spec, toId)
                ? "Connections inside a parallel branch are not supported on the canvas; edit the branch in the YAML."
                : "Unknown node on the canvas.");
        }

        var source = spec.Nodes[fromIndex];
        if (Leads(spec, toId, fromId))
        {
            return LoopBack(spec, fromIndex, toId);
        }

        var steps = FlowLinks.StepsOf(spec);
        if (FlowLinks.Of(steps).Any(l => l.Kind == FlowLinkKind.Next && IdEquals(l.From, fromId) && l.To is not null && IdEquals(l.To, toId)))
        {
            return new CanvasConnectResult(true, $"{toId} already follows {fromId}.");
        }

        MakeExplicit(spec);
        source = spec.Nodes[fromIndex];
        var hasElse = !FlowLinks.IsEnd(source.Flow.Next);
        ReplaceNode(spec, fromIndex, source with
        {
            Flow = source.IsDecision && hasElse
                ? source.Flow with { Cases = [.. source.Flow.Cases, new FlowCase(DecisionSubject.Type, "Bug", toId)] }
                : source.Flow with { Next = toId },
        });
        Sort(spec);
        Compact(spec);
        return new CanvasConnectResult(true, (source.IsDecision && hasElse
            ? $"{fromId} has a further way to {toId}; say in its details when it is taken."
            : $"{toId} now follows {fromId}.") + Unreached(spec));
    }

    /// <summary>Takes a connection away. What it led to stays, and the person is told when nothing leads there any more.</summary>
    public static CanvasConnectResult RemoveEdge(WorkflowSpec spec, WorkflowEdgeSpec edge)
    {
        if (edge.Kind == WorkflowEdgeKind.Loop)
        {
            return new CanvasConnectResult(ClearLoop(spec, edge.From), $"Loop edge from {edge.From} removed.");
        }

        var index = edge.Owner is null ? -1 : IndexOf(spec, edge.Owner);
        if (index < 0)
        {
            return new CanvasConnectResult(false, "This connection belongs to the parallel block. Remove the step it leads to.");
        }

        var node = spec.Nodes[index];
        ReplaceNode(spec, index, edge.Kind switch
        {
            WorkflowEdgeKind.Case => node with { Flow = node.Flow with { Cases = [.. node.Flow.Cases.Where((_, i) => i != edge.CaseIndex)] } },
            WorkflowEdgeKind.GiveUp => node with { Flow = node.Flow with { OnGiveUp = null } },
            WorkflowEdgeKind.Failure => node with { Flow = node.Flow with { OnFailure = null, OnGiveUp = null }, System = node.System is null ? null : node.System with { OnFailure = null } },
            _ => node with { Flow = node.Flow with { Next = StepFlow.End } },
        });
        Compact(spec);
        return new CanvasConnectResult(true, (edge.Kind == WorkflowEdgeKind.Next
            ? $"The run now ends after {edge.Owner}."
            : $"The connection from {edge.Owner} to {edge.To} is removed.") + Unreached(spec));
    }

    private static string Unreached(WorkflowSpec spec) => FlowLinks.Unreached(FlowLinks.StepsOf(spec)) is { Count: > 0 } lost
        ? $" Nothing leads to {string.Join(", ", lost)} now: connect or remove {(lost.Count == 1 ? "it" : "them")} before you save."
        : string.Empty;

    private static CanvasConnectResult LoopBack(WorkflowSpec spec, int index, string toId)
    {
        var source = spec.Nodes[index];
        if (source.System is { } system && system.Operation is not (SystemOperation.OpenPullRequest or SystemOperation.MergePullRequest or SystemOperation.Rollback))
        {
            ReplaceNode(spec, index, source with { System = source.System! with { OnFailure = toId } });
            return new CanvasConnectResult(true, $"When {source.Id} fails, the run goes back to {toId}.");
        }

        if (source.Branches is not null)
        {
            return new CanvasConnectResult(false, "A parallel branch cannot lead back. Put a step behind the block that decides, such as Consolidate findings.");
        }

        if (source.Question is null)
        {
            return new CanvasConnectResult(
                false,
                $"{source.Id} has no question — a back edge is a review loop and needs a question. Add a question to {source.Id} first.");
        }

        var loopChoice = source.Question.LoopChoice ?? source.Question.Choices.FirstOrDefault() ?? "retry";
        ReplaceNode(spec, index, source with { Question = source.Question with { LoopChoice = loopChoice, LoopTarget = toId } });
        return new CanvasConnectResult(true, $"Review loop: {source.Id} loops back to {toId} on choice '{loopChoice}'.");
    }

    /// <summary>True when the run can come from one step to the other without a loop.</summary>
    private static bool Leads(WorkflowSpec spec, string fromId, string toId)
    {
        var links = FlowLinks.Of(FlowLinks.StepsOf(spec)).Where(l => !l.IsLoop && l.To is not null).ToList();
        var open = new Stack<string>([fromId]);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (open.TryPop(out var id))
        {
            if (IdEquals(id, toId))
            {
                return true;
            }

            if (seen.Add(id))
            {
                links.Where(l => IdEquals(l.From, id)).ToList().ForEach(l => open.Push(l.To!));
            }
        }

        return false;
    }

    /// <summary>Names every successor, so that steps can change places without changing the flow.</summary>
    private static void MakeExplicit(WorkflowSpec spec) =>
        spec.Nodes = [.. spec.Nodes.Select((n, i) => n.Flow.Next is not null ? n
            : n with { Flow = n.Flow with { Next = i + 1 < spec.Nodes.Count ? spec.Nodes[i + 1].Id : StepFlow.End } })];

    /// <summary>Leaves out the successors that the order of the list says already.</summary>
    private static void Compact(WorkflowSpec spec) =>
        spec.Nodes = [.. spec.Nodes.Select((n, i) => n.Flow.Next is { } next
            && IdEquals(next, i + 1 < spec.Nodes.Count ? spec.Nodes[i + 1].Id : StepFlow.End) ? n with { Flow = n.Flow with { Next = null } } : n)];

    /// <summary>Orders the steps so that every connection but a loop leads down; otherwise they keep their order.</summary>
    private static void Sort(WorkflowSpec spec)
    {
        var links = FlowLinks.Of(FlowLinks.StepsOf(spec)).Where(l => l.To is not null && !IsBack(spec, l)).ToList();
        var left = spec.Nodes.ToList();
        var sorted = new List<WorkflowNodeSpec>();
        while (left.Count > 0)
        {
            var next = left.Find(n => !links.Exists(l => IdEquals(l.To!, n.Id) && left.Exists(f => IdEquals(f.Id, l.From)))) ?? left[0];
            left.Remove(next);
            sorted.Add(next);
        }

        spec.Nodes = sorted;
    }

    private static bool IsBack(WorkflowSpec spec, FlowLink link) =>
        link.Kind == FlowLinkKind.Failure && spec.Nodes[IndexOf(spec, link.From)].System is not null && link.IsLoop;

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

    /// <summary>True when the node sits inside a parallel branch instead of the top-level sequence.</summary>
    private static bool BelongsToBranch(WorkflowSpec spec, string nodeId) =>
        spec.Nodes.Any(n => n.Branches?.Any(b => b.Any(m => IdEquals(m.Id, nodeId))) is true);

    private static bool IdEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static string UniqueId(WorkflowSpec spec, string baseId)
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
