using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Collections;

internal readonly record struct ReviewDelta(ulong CollectionId, ModChange Change);

internal sealed record ReviewMod(WorkshopMember Mod, ReviewDelta[] Deltas, bool? Subscription,
    string Summary, string Protection);

internal sealed partial class CollectionProfile
{
    private readonly Dictionary<ulong, CollectionChange> changes = new();
    private Dictionary<ulong, WorkshopCollection> reviewed = new();
    private readonly HashSet<ReviewDelta> ignoredChanges = new();

    private Dictionary<ulong, string> followedModSources;
    internal int ReviewVersion { get; private set; }
    internal CollectionChange Change(ulong id) => changes.GetValueOrDefault(id);
    internal IReadOnlyDictionary<ulong, CollectionChange> Changes => changes;

    internal bool MarkReviewed(IReadOnlyList<WorkshopCollection> snapshots, bool all, out bool stale)
    {
        stale = false;
        if (snapshots == null || snapshots.Count == 0 || all && snapshots.Count != changes.Count ||
            !all && snapshots.Count != 1)
        {
            stale = true;
            return false;
        }

        var baselines = new Dictionary<ulong, WorkshopCollection>(snapshots.Count);

        foreach (var snapshot in snapshots)
        {
            if (snapshot == null || !changes.TryGetValue(snapshot.Id, out var change) ||
                !ReferenceEquals(change.After, snapshot) || !ReferenceEquals(Get(snapshot.Id), snapshot) ||
                !baselines.TryAdd(snapshot.Id, snapshot))
            {
                stale = true;
                return false;
            }
        }

        try
        {
            Save(collections, baselineOverrides: baselines);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (var id in baselines.Keys)
            SetReviewChange(id, null);

        return true;
    }

    internal void SetChangeIgnored(ReviewMod row, bool value)
    {
        foreach (var delta in row.Deltas)
        {
            if (value)
                ignoredChanges.Add(delta);
            else
                ignoredChanges.Remove(delta);
        }

        ReviewVersion++;
    }

    internal IEnumerable<ReviewDelta> ReviewDeltas(ulong collectionId = 0)
    {
        if (collectionId != 0)
        {
            if (changes.TryGetValue(collectionId, out var change))
                foreach (var mod in change.Mods)
                    yield return new(collectionId, mod);

            yield break;
        }

        foreach (var (id, change) in changes)
            foreach (var mod in change.Mods)
                yield return new(id, mod);
    }

    internal IEnumerable<ReviewMod> ReviewMods(ulong collectionId = 0)
    {
        foreach (var group in ReviewDeltas(collectionId).Where(delta => IsVisible(delta, dismissed: false))
            .GroupBy(delta => delta.Change.Mod.Id))
            yield return BuildReviewMod(group.ToArray(), dismissed: false);
    }

    internal IEnumerable<(ulong CollectionId, ReviewMod Mod)> DismissedReviewMods()
    {
        foreach (var group in ReviewDeltas().Where(delta => IsVisible(delta, dismissed: true))
            .GroupBy(delta => (delta.CollectionId, delta.Change.Mod.Id)))
            yield return (group.Key.CollectionId, BuildReviewMod(group.ToArray(), dismissed: true));
    }

    internal IEnumerable<ulong> ConfirmedReviewRemovals(ulong scope, IReadOnlySet<ReviewDelta> confirmed)
    {
        if (LoadError != null || IgnoreLoadError != null || confirmed.Count == 0)
            yield break;

        HashSet<ulong> removals = null;
        foreach (var delta in ReviewDeltas(scope))
            if (delta.Change is { Before: { } before, After: null } && confirmed.Contains(delta) &&
                IsVisible(delta, dismissed: false) && !FollowedModSources.ContainsKey(before.Id) &&
                (removals ??= new()).Add(before.Id))
                yield return before.Id;
    }

    internal bool CanDispatchReviewRemoval(ulong id, bool enabled) =>
        !enabled && LoadError == null && AllowsSubscription(id) && !FollowedModSources.ContainsKey(id);

    private bool IsVisible(ReviewDelta delta, bool dismissed) =>
        !IsIgnored(delta.Change.Mod.Id) && ignoredChanges.Contains(delta) == dismissed;

    private ReviewMod BuildReviewMod(ReviewDelta[] deltas, bool dismissed)
    {
        WorkshopMember mod = null;
        var added = false;
        var removed = false;
        var updated = false;
        var availableAddition = false;

        foreach (var delta in deltas)
        {
            var change = delta.Change;
            mod ??= change.After;
            if (change.Before == null)
            {
                added = true;
                availableAddition |= change.Subscription == true;
            }
            else if (change.After == null)
                removed = true;
            else
                updated = true;
        }

        mod ??= deltas[0].Change.Mod;
        var protection = removed ? FollowedModSources.GetValueOrDefault(mod.Id) : null;
        bool? subscription = null;
        if (!dismissed)
        {
            if (availableAddition && AllowsSubscription(mod.Id))
                subscription = true;
            else if (!added && removed && protection == null)
                subscription = false;
        }

        var summary = added && removed ? "+ Added · − Removed" : added ? "+ Added" : removed ? "− Removed" : "Updated";
        if (updated && (added || removed))
            summary += " · Updated";

        return new(mod, deltas, subscription, summary, protection);
    }

    private Dictionary<ulong, string> FollowedModSources => followedModSources ??= IndexFollowedModSources();

    private Dictionary<ulong, string> IndexFollowedModSources()
    {
        var followedBy = new Dictionary<ulong, string>();
        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (!member.IsCollection)
                    followedBy.TryAdd(member.Id, collection.Title);

        return followedBy;
    }

    private void SetReviewChange(ulong id, CollectionChange change)
    {
        if (change == null)
        {
            changes.Remove(id);
            if (ignoredChanges.Count != 0)
                ignoredChanges.RemoveWhere(delta => delta.CollectionId == id);
            return;
        }

        changes[id] = change;
        if (ignoredChanges.Count != 0 && ignoredChanges.Any(delta => delta.CollectionId == id))
        {
            var current = change.Mods.ToHashSet();
            ignoredChanges.RemoveWhere(delta => delta.CollectionId == id && !current.Contains(delta.Change));
        }
    }
}
