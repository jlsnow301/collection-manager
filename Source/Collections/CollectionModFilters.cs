using System;
using System.Collections.Generic;

namespace Collections;

internal enum CollectionModFilter
{
    Missing,
    Invalid,
    All,
    Ignored
}

internal static class CollectionModFilters
{
    internal static void Apply(WorkshopMember[] members, List<WorkshopMember> mods, List<WorkshopMember> nestedCollections,
        CollectionModFilter filter, Func<ulong, bool> isInstalled, Func<ulong, bool> isIgnored,
        string query = "")
    {
        mods.Clear();
        nestedCollections.Clear();

        foreach (var member in members)
        {
            if (!member.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            if (member.IsCollection)
            {
                if (filter == CollectionModFilter.All || filter == CollectionModFilter.Invalid && !member.Available)
                    nestedCollections.Add(member);

                continue;
            }

            var show = filter switch
            {
                CollectionModFilter.Invalid => !member.Available,
                CollectionModFilter.Ignored => isIgnored(member.Id),
                CollectionModFilter.Missing => member.Available && !isIgnored(member.Id) && !isInstalled(member.Id),
                _ => true
            };
            if (show)
                mods.Add(member);
        }
    }

    internal static int CountUnavailable(WorkshopMember[] members)
    {
        var count = 0;

        foreach (var member in members)
            if (!member.Available)
                count++;

        return count;
    }
}
