using System;
using System.Collections.Generic;

namespace Collections;

internal enum CollectionModFilter
{
    Missing,
    All,
    IgnoredOnly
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
                if (filter == CollectionModFilter.All)
                    nestedCollections.Add(member);
                continue;
            }
            var show = filter switch
            {
                CollectionModFilter.IgnoredOnly => isIgnored(member.Id),
                CollectionModFilter.Missing => !isIgnored(member.Id) && !isInstalled(member.Id),
                _ => true
            };
            if (show)
                mods.Add(member);
        }
    }

    internal static void CollectModIds(WorkshopCollection collection, HashSet<ulong> ids)
    {
        ids.Clear();
        foreach (var member in collection.Members)
            if (!member.IsCollection)
                ids.Add(member.Id);
    }
}
