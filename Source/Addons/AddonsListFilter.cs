using System;
using System.Collections.Generic;

namespace Collections;

internal sealed class AddonsListFilter
{
    private HashSet<ulong> memberIds = new();
    private HashSet<ulong> nextMemberIds = new();

    internal ulong? Id { get; private set; }
    internal string Label { get; private set; } = "All";
    internal long SnapshotVersion { get; private set; }

    internal void Update(ulong? id, IReadOnlyList<WorkshopCollection> followed)
    {
        nextMemberIds.Clear();
        Id = id == 0 ? 0 : null;
        Label = id == 0 ? "Mine" : "All";
        if (id != null)
        {
            foreach (var collection in followed)
            {
                if (id != 0 && collection.Id != id)
                    continue;

                foreach (var member in collection.Members)
                    if (!member.IsCollection)
                        nextMemberIds.Add(member.Id);

                if (id != 0)
                {
                    Id = id;
                    Label = collection.Title;
                    break;
                }
            }
        }

        (memberIds, nextMemberIds) = (nextMemberIds, memberIds);
        nextMemberIds.Clear();
        SnapshotVersion++;
    }

    internal bool Includes(ulong publishedId) => Id switch
    {
        null => true,
        0 => !memberIds.Contains(publishedId),
        _ => publishedId != 0 && memberIds.Contains(publishedId)
    };
}

internal sealed class AddonsListProjectionCache<T> where T : class
{
    private T[] sourceSnapshot = Array.Empty<T>();
    private T[] nativeOrderSnapshot = Array.Empty<T>();
    private int sourceCount;
    private int nativeOrderCount;
    private ulong? filterId;
    private long filterSnapshotVersion;
    private long installedVersion;
    private string search = "";
    private bool initialized;

    internal bool Update(AddonsListFilter filter, IReadOnlyList<T> source, IReadOnlyList<T> nativeOrder,
        List<T> visible, long currentInstalledVersion, string currentSearch, Func<T, ulong> publishedFileId)
    {
        if (initialized && filterId == filter.Id && filterSnapshotVersion == filter.SnapshotVersion
            && installedVersion == currentInstalledVersion && string.Equals(search, currentSearch, System.StringComparison.Ordinal)
            && Matches(source, sourceSnapshot, sourceCount) && Matches(nativeOrder, nativeOrderSnapshot, nativeOrderCount))
            return false;

        Capture(source, ref sourceSnapshot, out sourceCount);
        Capture(nativeOrder, ref nativeOrderSnapshot, out nativeOrderCount);
        filterId = filter.Id;
        filterSnapshotVersion = filter.SnapshotVersion;
        installedVersion = currentInstalledVersion;
        search = currentSearch;
        initialized = true;

        visible.Clear();

        foreach (var item in source)
            if (filter.Includes(publishedFileId(item)))
                visible.Add(item);

        return true;
    }

    private static bool Matches(IReadOnlyList<T> source, T[] snapshot, int count)
    {
        if (source.Count != count)
            return false;

        for (var index = 0; index < count; index++)
            if (!ReferenceEquals(source[index], snapshot[index]))
                return false;

        return true;
    }

    private static void Capture(IReadOnlyList<T> source, ref T[] snapshot, out int count)
    {
        count = source.Count;
        if (snapshot.Length < count)
            Array.Resize(ref snapshot, Math.Max(count, snapshot.Length * 2));

        for (var index = 0; index < count; index++)
            snapshot[index] = source[index];
    }
}
