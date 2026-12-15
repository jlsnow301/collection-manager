using System;
using System.Collections.Generic;
using System.Linq;

namespace Collections;

internal readonly record struct ModChange(WorkshopMember Before, WorkshopMember After)
{
    internal WorkshopMember Mod => After ?? Before;
    internal bool? Subscription => Before == null && After.Available ? true : After == null ? false : null;
}

internal sealed record CollectionChange(WorkshopCollection Before, WorkshopCollection After,
    IReadOnlyList<ModChange> Mods, int Added, int Removed, bool Reordered, bool NestedChanged)
{
    internal string Details { get; } = string.Join(" · ", Notes(Before, After, Reordered, NestedChanged));
    internal IReadOnlyList<WorkshopMember> PendingRemovals { get; private init; }

    private static IEnumerable<string> Notes(WorkshopCollection before, WorkshopCollection after, bool reordered, bool nestedChanged)
    {
        if (before.Title != after.Title) yield return $"Previously: {CollectionProvenance.InlineText(before.Title)}";

        if (reordered) yield return "Order changed";

        if (nestedChanged) yield return "Nested collections changed";
    }

    internal static bool SameSnapshot(WorkshopCollection left, WorkshopCollection right) => left.Id == right.Id &&
        left.Title == right.Title && left.Members.AsSpan().SequenceEqual(right.Members);

    internal static CollectionChange Between(WorkshopCollection before, WorkshopCollection after,
        IReadOnlyList<WorkshopMember> pendingRemovals = null)
    {
        if (SameSnapshot(before, after))
        {
            if (pendingRemovals == null)
                return null;

            return new(before, after, pendingRemovals.Select(member => new ModChange(member, null)).ToArray(),
                0, pendingRemovals.Count, false, false)
            { PendingRemovals = pendingRemovals };
        }

        var previous = Index(before.Members);
        var current = Index(after.Members);
        var mods = new List<ModChange>();
        var added = 0;
        var removed = 0;

        foreach (var member in after.Members)
        {
            if (member.IsCollection)
                continue;

            var old = previous.GetValueOrDefault(Key(member));
            if (old == member)
                continue;

            mods.Add(new(old, member));
            if (old == null)
                added++;
        }

        foreach (var member in before.Members)
        {
            if (member.IsCollection || current.ContainsKey(Key(member)))
                continue;
            mods.Add(new(member, null));
            removed++;
        }

        if (pendingRemovals != null)
            foreach (var member in pendingRemovals)
            {
                mods.Add(new(member, null));
                removed++;
            }

        var reordered = !before.Members.Select(Key).Where(current.ContainsKey)
            .SequenceEqual(after.Members.Select(Key).Where(previous.ContainsKey));
        var nestedChanged = !before.Members.Where(member => member.IsCollection)
            .SequenceEqual(after.Members.Where(member => member.IsCollection));

        return new(before, after, mods, added, removed, reordered, nestedChanged) { PendingRemovals = pendingRemovals };
    }

    private static Dictionary<(ulong, bool), WorkshopMember> Index(WorkshopMember[] members)
    {
        var index = new Dictionary<(ulong, bool), WorkshopMember>(members.Length);

        foreach (var member in members)
            index[Key(member)] = member;

        return index;
    }

    private static (ulong, bool) Key(WorkshopMember member) => (member.Id, member.IsCollection);
}
