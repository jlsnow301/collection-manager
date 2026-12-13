using System;
using System.Collections.Generic;

namespace Collections;

internal sealed class AddonsListFilter
{
    private readonly HashSet<ulong> memberIds = new();

    internal ulong? Id { get; private set; }
    internal string Label { get; private set; } = "All";
    internal long SnapshotVersion { get; private set; }

    internal void Update(ulong? id, IReadOnlyList<WorkshopCollection> followed)
    {
        memberIds.Clear();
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
                        memberIds.Add(member.Id);

                if (id != 0)
                {
                    Id = id;
                    Label = collection.Title;
                    break;
                }
            }
        }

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
    private int sourceCount;
    private long filterSnapshotVersion;
    private long installedVersion;
    private bool initialized;

    internal AddonsListFilter Filter { get; } = new();
    internal List<T> Visible { get; } = new();

    internal void Update(IReadOnlyList<T> source, long currentInstalledVersion, Func<T, ulong> publishedFileId)
    {
        if (Filter.Id == null)
        {
            if (initialized)
            {
                Array.Clear(sourceSnapshot, 0, sourceCount);
                sourceCount = 0;
                Visible.Clear();
                initialized = false;
            }

            return;
        }

        if (initialized && filterSnapshotVersion == Filter.SnapshotVersion
            && installedVersion == currentInstalledVersion && Matches(source, sourceSnapshot, sourceCount))
            return;

        var count = source.Count;
        if (sourceSnapshot.Length < count)
            Array.Resize(ref sourceSnapshot, Math.Max(count, sourceSnapshot.Length * 2));
        else if (count < sourceCount)
            Array.Clear(sourceSnapshot, count, sourceCount - count);

        Visible.Clear();
        for (var index = 0; index < count; index++)
        {
            var item = source[index];
            sourceSnapshot[index] = item;
            if (Filter.Includes(publishedFileId(item)))
                Visible.Add(item);
        }

        sourceCount = count;
        filterSnapshotVersion = Filter.SnapshotVersion;
        installedVersion = currentInstalledVersion;
        initialized = true;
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
}
