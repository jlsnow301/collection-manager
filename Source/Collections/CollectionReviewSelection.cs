using System.Collections.Generic;
using System.Linq;

namespace Collections;

internal sealed class CollectionReviewSelection
{
    private readonly HashSet<ulong> excludedAdditions = new();
    private readonly HashSet<ReviewDelta> selectedRemovals = new();
    private readonly List<ReviewMod> eligible = new();
    private readonly Dictionary<ulong, (bool Eligible, string Status)> states = new();

    internal int EligibleCount => eligible.Count;
    internal int SubscriptionCount { get; private set; }
    internal int UnsubscriptionCount { get; private set; }
    internal int SelectedCount => SubscriptionCount + UnsubscriptionCount;

    internal (bool Eligible, string Status) State(ulong id) => states.GetValueOrDefault(id);

    internal void ClearEligibility()
    {
        states.Clear();
        eligible.Clear();
        SubscriptionCount = UnsubscriptionCount = 0;
    }

    internal void Add(ReviewMod mod, string blocked, string status)
    {
        var canChoose = mod.Subscription.HasValue && blocked == null;
        states.Add(mod.Mod.Id, (canChoose, status));
        if (!canChoose)
            return;

        eligible.Add(mod);
        var subscribe = mod.Subscription.Value;
        if (IsChosen(mod, subscribe))
            UpdateCount(subscribe, 1);
    }

    internal bool IsChosen(ReviewMod mod, bool subscribe) => subscribe ? !excludedAdditions.Contains(mod.Mod.Id)
        : mod.Deltas.Any(selectedRemovals.Contains);

    internal void SetAll(bool chosen)
    {
        foreach (var mod in eligible)
            SetChosen(mod, chosen);
    }

    internal void SetChosen(ReviewMod mod, bool chosen)
    {
        if (mod.Subscription is not { } subscribe || !State(mod.Mod.Id).Eligible || chosen == IsChosen(mod, subscribe))
            return;

        if (subscribe)
        {
            if (chosen) excludedAdditions.Remove(mod.Mod.Id); else excludedAdditions.Add(mod.Mod.Id);
        }
        else
            foreach (var delta in mod.Deltas)
            {
                if (chosen) selectedRemovals.Add(delta); else selectedRemovals.Remove(delta);
            }

        UpdateCount(subscribe, chosen ? 1 : -1);
    }

    internal IEnumerable<ReviewMod> Chosen(bool subscribe) =>
        eligible.Where(mod => mod.Subscription == subscribe && IsChosen(mod, subscribe));

    internal void Acknowledge(HashSet<ReviewDelta> acknowledged, IEnumerable<ReviewDelta> remaining)
    {
        selectedRemovals.ExceptWith(acknowledged);
        if (excludedAdditions.Count == 0)
            return;

        var remainingIds = remaining.Select(delta => delta.Change.Mod.Id).ToHashSet();
        foreach (var delta in acknowledged)
            if (!remainingIds.Contains(delta.Change.Mod.Id))
                excludedAdditions.Remove(delta.Change.Mod.Id);
    }

    private void UpdateCount(bool subscribe, int delta)
    {
        if (subscribe) SubscriptionCount += delta; else UnsubscriptionCount += delta;
    }
}
