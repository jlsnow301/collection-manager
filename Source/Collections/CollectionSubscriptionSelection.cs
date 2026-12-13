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

    internal int CountHidden(IReadOnlyList<WorkshopMember> shown)
    {
        var hidden = SelectedCount;
        for (var i = 0; hidden > 0 && i < shown.Count; i++)
        {
            var id = shown[i].Id;
            if (IsEligible(id) && IsSelected(id))
                hidden--;
        }
        return hidden;
    }

    internal void ClearEligibility()
    {
        eligible.Clear();
        SelectedCount = 0;
    }

    internal void AddEligible(ulong id)
    {
        if (eligible.Add(id) && IsSelected(id))
            SelectedCount++;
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
