using System;
using System.Collections.Generic;
using System.Linq;

namespace Collections;

internal enum CollectionAppendStatus
{
    NestedCollection,
    Unavailable,
    Ignored,
    NotInstalled,
    AlreadyEnabled,
    Duplicate,
    Append,
    Conflict
}

internal sealed record CollectionAppendRow<T>(ulong CollectionId, string CollectionTitle, WorkshopMember Member,
    CollectionAppendStatus Status, string Detail, T Mod) where T : class;

internal sealed class CollectionAppendPlan<T>(List<CollectionAppendRow<T>> rows) where T : class
{
    internal List<CollectionAppendRow<T>> Rows { get; } = rows;
    internal IEnumerable<T> Additions => Rows.Where(row => row.Status == CollectionAppendStatus.Append)
        .Select(row => row.Mod);
}

internal static class CollectionAppendPlanner
{
    internal static CollectionAppendPlan<T> Build<T>(IReadOnlyList<WorkshopCollection> collections,
        IEnumerable<T> active, Func<ulong, T> installed, Func<T, string> packageId, Func<T, ulong> workshopId,
        Func<ulong, bool> ignored) where T : class
    {
        var activePackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var activeWorkshopIds = new HashSet<ulong>();
        var seenWorkshopIds = new HashSet<ulong>();
        foreach (var mod in active)
        {
            if (mod == null)
                continue;
            var package = packageId(mod);
            if (!string.IsNullOrWhiteSpace(package))
            {
                activePackageIds.Add(package);
                seenPackageIds.Add(package);
            }
            var id = workshopId(mod);
            if (id != 0)
            {
                activeWorkshopIds.Add(id);
                seenWorkshopIds.Add(id);
            }
        }

        var rows = new List<CollectionAppendRow<T>>();
        foreach (var collection in collections)
        {
            foreach (var member in collection.Members)
            {
                if (member.IsCollection)
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.NestedCollection,
                        member.Available ? "Nested collections are not expanded." : "Unavailable nested collection; not expanded.", null));
                    continue;
                }
                var isIgnored = ignored(member.Id);
                if (!member.Available)
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.Unavailable,
                        isIgnored ? "Unavailable in the collection snapshot; also ignored in Collections." :
                            "Unavailable in the collection snapshot.", null));
                    continue;
                }
                if (isIgnored)
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.Ignored,
                        "Ignored in Collections.", null));
                    continue;
                }

                var mod = installed(member.Id);
                if (mod == null)
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.NotInstalled,
                        "Not installed; nothing will be downloaded.", null));
                    continue;
                }

                var package = packageId(mod);
                if (activeWorkshopIds.Contains(member.Id) || !string.IsNullOrWhiteSpace(package) && activePackageIds.Contains(package))
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.AlreadyEnabled,
                        "Already enabled.", mod));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(package))
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.Conflict,
                        "Installed mod has no usable package ID.", mod));
                    continue;
                }
                if (seenWorkshopIds.Contains(member.Id) || !seenPackageIds.Add(package))
                {
                    rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.Duplicate,
                        "Duplicate workshop ID or package ID; the first occurrence is kept.", mod));
                    continue;
                }
                if (member.Id != 0)
                    seenWorkshopIds.Add(member.Id);
                rows.Add(new(collection.Id, collection.Title, member, CollectionAppendStatus.Append,
                    "Will append in collection order.", mod));
            }
        }
        return new(rows);
    }
}
