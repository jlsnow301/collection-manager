using System;
using System.Collections.Generic;

namespace Collections;

internal sealed class CollectionSubscriptionSelection
{
    private readonly HashSet<ulong> eligible = new();
    private readonly HashSet<ulong> exceptions = new();
    private bool selectByDefault = true;

    internal int EligibleCount => eligible.Count;
    internal int SelectedCount { get; private set; }
    internal bool IsEligible(ulong id) => eligible.Contains(id);
    internal bool IsSelected(ulong id) => selectByDefault != exceptions.Contains(id);

    internal void Refresh(WorkshopMember[] members, Func<ulong, bool> isIgnored, Func<ulong, bool> canSubscribe)
    {
        eligible.Clear();
        SelectedCount = 0;
        foreach (var member in members)
        {
            if (!member.IsCollection && member.Available && !isIgnored(member.Id) && canSubscribe(member.Id) &&
                eligible.Add(member.Id) && IsSelected(member.Id))
                SelectedCount++;
        }
    }

    internal void SetAll(bool selected)
    {
        selectByDefault = selected;
        exceptions.Clear();
        SelectedCount = selected ? EligibleCount : 0;
    }

    internal void SetSelected(ulong id, bool selected)
    {
        if (selected == IsSelected(id) || !IsEligible(id))
            return;
        if (selected == selectByDefault)
            exceptions.Remove(id);
        else
            exceptions.Add(id);
        SelectedCount += selected ? 1 : -1;
    }

    internal IEnumerable<ulong> SelectedIds()
    {
        foreach (var id in eligible)
            if (IsSelected(id))
                yield return id;
    }
}
