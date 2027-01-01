namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>Keeps a copy of the tickets of a tracker, and what was planned for them.</summary>
public sealed class BacklogMirror(IBacklogItemStore itemStore, IBacklogSourceFactory sources)
{
    /// <summary>Reads the tracker again; without a connection the copy stays.</summary>
    public async Task RefreshAsync(ProjectBacklog backlog, CancellationToken cancellationToken)
    {
        if (backlog.SourceType != BacklogSourceType.Local)
        {
            await this.TakeAsync(backlog.Id, await sources.Create(backlog.SourceType).GetItemsAsync(backlog, cancellationToken), cancellationToken);
        }
    }

    /// <summary>Takes the tickets over and closes here what is no longer open there.</summary>
    /// <returns>The items as they are kept, in the order of the plan.</returns>
    public async Task<IReadOnlyList<BacklogItem>> TakeAsync(Guid backlogId, BacklogItemsResult result, CancellationToken cancellationToken)
    {
        if (!result.Connected)
        {
            return [];
        }

        var kept = new List<BacklogItem>();
        foreach (var item in result.Items)
        {
            kept.Add(await this.MirrorItemAsync(backlogId, item, cancellationToken));
        }

        await this.LinkParentsAsync(backlogId, kept, cancellationToken);
        if (result.IsComplete)
        {
            var open = kept.Select(i => i.Id).ToHashSet();
            foreach (var gone in (await itemStore.ListAsync(backlogId, cancellationToken))
                .Where(i => i.ExternalId is not null && !open.Contains(i.Id) && i.State is BacklogItemState.Open or BacklogItemState.InProgress))
            {
                gone.State = BacklogItemState.Closed;
                await itemStore.UpdateAsync(gone, [], cancellationToken);
            }
        }

        return [.. kept.OrderBy(i => i.Wave ?? int.MaxValue).ThenBy(i => i.Rank ?? int.MaxValue)];
    }

    /// <summary>After all of them are here: a part may be listed before the whole.</summary>
    private async Task LinkParentsAsync(Guid backlogId, List<BacklogItem> kept, CancellationToken cancellationToken)
    {
        if (!kept.Exists(i => i.ExternalId is not null && (i.ParentKey is not null || i.ParentId is not null)))
        {
            return;
        }

        var ids = (await itemStore.ListAsync(backlogId, cancellationToken)).Where(i => i.ExternalId is not null).ToDictionary(i => i.ExternalId!, i => i.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var item in kept.Where(i => i.ExternalId is not null))
        {
            var parent = item.ParentKey is { } key && ids.TryGetValue(key, out var id) && id != item.Id ? id : (Guid?)null;
            if (item.ParentId != parent)
            {
                item.ParentId = parent;
                await itemStore.UpdateAsync(item, [], cancellationToken);
            }
        }
    }

    /// <summary>
    /// Persists the fetched item keyed on (backlogId, externalId): a first
    /// fetch inserts it, later fetches update what the source says
    /// in place so the item id — and with it the task link — stays stable.
    /// Items without an external id (local items) are already persisted and
    /// returned unchanged.
    /// </summary>
    private async Task<BacklogItem> MirrorItemAsync(
        Guid backlogId, BacklogItem fetched, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fetched.ExternalId))
        {
            return fetched;
        }

        // Remote bodies are unlimited (GitHub issue bodies reach tens of
        // thousands of characters); the mirrored row has finite columns, so
        // clamp here — the single place where remote content enters.
        fetched.ExternalId = Truncate(fetched.ExternalId, 200)!;
        fetched.Title = Truncate(fetched.Title, MaxItemTitleLength)!;
        fetched.Description = Truncate(fetched.Description, MaxItemDescriptionLength);

        var existing = await itemStore.FindAsync(backlogId, fetched.ExternalId, cancellationToken);
        if (existing is null)
        {
            await itemStore.AddAsync(fetched, cancellationToken);
            return fetched;
        }

        existing.ParentKey = fetched.ParentKey;
        if (existing.Title == fetched.Title && existing.Description == fetched.Description && existing.ItemTypeName == fetched.ItemTypeName
            && existing.State == fetched.State && existing.Labels.SequenceEqual(fetched.Labels) && existing.LinkKeys.SequenceEqual(fetched.LinkKeys))
        {
            return existing;
        }

        existing.Title = fetched.Title;
        existing.Description = fetched.Description;
        existing.ItemTypeName = fetched.ItemTypeName;
        existing.State = fetched.State;
        existing.Labels = fetched.Labels;
        existing.LinkKeys = fetched.LinkKeys;
        await itemStore.UpdateAsync(existing, [], cancellationToken);
        return existing;
    }

    /// <summary>Persistence limit of <c>backlog_items.title</c>.</summary>
    internal const int MaxItemTitleLength = 300;

    /// <summary>Persistence limit of <c>backlog_items.description</c>.</summary>
    internal const int MaxItemDescriptionLength = 4000;

    internal static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
