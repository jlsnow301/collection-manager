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
    private readonly Dictionary<ulong, CollectionChange> visibleChanges = new();
    private int visibleReviewVersion = -1;

    private Dictionary<ulong, string> followedModSources;
    internal int ReviewVersion { get; private set; }
    internal CollectionChange Change(ulong id) => Changes.GetValueOrDefault(id);

    internal IReadOnlyDictionary<ulong, CollectionChange> Changes
    {
        get
        {
            if (ignored.Count == 0)
                return changes;

            if (visibleReviewVersion == ReviewVersion)
                return visibleChanges;

            visibleChanges.Clear();
            foreach (var (id, change) in changes)
            {
                var visibleCount = 0;
                var added = 0;
                foreach (var mod in change.Mods)
                {
                    if (!IsVisible(mod))
                        continue;

                    visibleCount++;
                    if (mod.Before == null)
                        added++;
                }

                if (visibleCount == 0 && change.Details.Length == 0)
                    continue;

                visibleChanges.Add(id, visibleCount == change.Mods.Count ? change : change with
                {
                    Mods = change.Mods.Where(IsVisible).ToArray(),
                    Added = added
                });
            }

            visibleReviewVersion = ReviewVersion;
            return visibleChanges;
        }
    }

    internal bool MarkReviewed(IReadOnlyList<WorkshopCollection> snapshots, bool all, out bool stale)
    {
        stale = false;
        var visible = Changes;
        if (snapshots == null || snapshots.Count == 0 || all && snapshots.Count != visible.Count ||
            !all && snapshots.Count != 1)
        {
            stale = true;
            return false;
        }

        var acknowledgments = new Dictionary<ulong, CollectionChange>(snapshots.Count);

        foreach (var snapshot in snapshots)
        {
            if (snapshot == null || !visible.TryGetValue(snapshot.Id, out var change) ||
                !ReferenceEquals(change.After, snapshot) || !ReferenceEquals(Get(snapshot.Id), snapshot) ||
                !acknowledgments.TryAdd(snapshot.Id, null))
            {
                stale = true;
                return false;
            }
        }

        try
        {
            Save(collections, reviewUpdates: acknowledgments);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return true;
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
        foreach (var group in ReviewDeltas(collectionId).Where(delta => IsVisible(delta.Change))
            .GroupBy(delta => delta.Change.Mod.Id))
            yield return BuildReviewMod(group.ToArray());
    }

    internal IEnumerable<ulong> ConfirmedReviewRemovals(ulong scope, IReadOnlySet<ReviewDelta> confirmed)
    {
        if (LoadError != null || IgnoreLoadError != null || confirmed.Count == 0)
            yield break;

        HashSet<ulong> removals = null;
        foreach (var delta in ReviewDeltas(scope))
            if (delta.Change is { Before: { } before, After: null } && confirmed.Contains(delta) &&
                CanDispatchReviewRemoval(before.Id) &&
                (removals ??= new()).Add(before.Id))
                yield return before.Id;
    }

    internal bool CanDispatchReviewRemoval(ulong id) =>
        LoadError == null && AllowsSubscription(id) && !FollowedModSources.ContainsKey(id);

    private bool IsVisible(ModChange change) => change.After == null || !IsIgnored(change.Mod.Id);

    private ReviewMod BuildReviewMod(ReviewDelta[] deltas)
    {
        WorkshopMember mod = null;
        var added = false;
        var removed = false;
        var renamed = false;
        var becameUnavailable = false;
        var becameAvailable = false;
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
            {
                renamed |= change.Before.Title != change.After.Title;
                becameUnavailable |= change.Before.Available && !change.After.Available;
                becameAvailable |= !change.Before.Available && change.After.Available;
            }
        }

        mod ??= deltas[0].Change.Mod;
        var protection = removed ? FollowedModSources.GetValueOrDefault(mod.Id) : null;
        bool? subscription = null;
        if (availableAddition && AllowsSubscription(mod.Id))
            subscription = true;
        else if (!added && removed && protection == null && AllowsSubscription(mod.Id))
            subscription = false;

        var summary = added && removed ? "+ Added · − Removed" : added ? "+ Added" : removed ? "− Removed" : "";
        if (renamed)
            Append("Renamed");
        if (becameUnavailable)
            Append("Now unavailable");
        if (becameAvailable)
            Append("Available again");

        return new(mod, deltas, subscription, summary, protection);

        void Append(string label) => summary = summary.Length == 0 ? label : $"{summary} · {label}";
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
}
