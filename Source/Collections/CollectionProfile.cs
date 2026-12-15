using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static Collections.CollectionProfileStore;

namespace Collections;

internal readonly record struct CollectionListEntry(ulong Id, string Title, WorkshopCollection Followed, WorkshopCollection SuggestedBy,
    WorkshopCollection Preview = null, bool Unfollowed = false);

internal sealed partial class CollectionProfile
{
    private readonly string path;
    private readonly string ignoredPath;
    private readonly HashSet<ulong> ignored = new();
    private readonly Dictionary<ulong, WorkshopCollection> collectionsById = new();
    private readonly Dictionary<ulong, WorkshopCollection> unfollowedById = new();
    private IReadOnlyList<CollectionListEntry> entries;
    internal long IgnoreVersion { get; private set; }
    private WorkshopCollection[] collections = [];
    private WorkshopCollection[] unfollowed = [];

    internal CollectionProfile(string path, Func<ulong, Task<WorkshopCollection>> fetch = null)
    {
        this.path = path;
        ignoredPath = Path.ChangeExtension(path, ".ignored.xml");
        this.fetch = fetch;
        try
        {
            var saved = ReadCollections(path);

            collections = saved.Where(entry => !entry.Unfollowed).Select(entry => entry.Snapshot()).ToArray();
            unfollowed = saved.Where(entry => entry.Unfollowed).Select(entry => entry.Snapshot()).ToArray();

            foreach (var collection in collections)
                collectionsById.Add(collection.Id, collection);

            foreach (var collection in unfollowed)
                unfollowedById.Add(collection.Id, collection);

            foreach (var entry in saved)
            {
                if (entry.Unfollowed || entry.Reviewed == null && entry.PendingRemovals == null)
                    continue;

                var current = collectionsById[entry.Id];
                var baseline = entry.Reviewed == null ? current : entry.ReviewedSnapshot();
                if (CollectionChange.Between(baseline, current, entry.PendingRemovals) is { } change)
                    changes.Add(entry.Id, change);
            }
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            LoadError = "Could not read followed collections. Check Config/Collections.xml or its legacy backup and restart.";
        }

        try
        {
            ignored.UnionWith(ReadIgnored(ignoredPath));
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            IgnoreLoadError = "Could not read ignored mods. Check Config/Collections.ignored.xml or its legacy backup and restart.";
        }

        foreach (var collection in collections)
            Start(collection.Id, follow: false, startup: true);
    }

    internal string LoadError { get; }
    internal string IgnoreLoadError { get; }

    internal bool IsIgnored(ulong id) => ignored.Contains(id);

    internal bool AllowsSubscription(ulong id) => IgnoreLoadError == null && !IsIgnored(id);

    internal IReadOnlyCollection<ulong> IgnoredMods => ignored;

    internal bool SetIgnored(ulong id, bool value)
    {
        if (IgnoreLoadError != null)
            return false;

        if (!(value ? ignored.Add(id) : ignored.Remove(id)))
            return true;

        try
        {
            SaveIgnored(ignoredPath, ignored);
            IgnoreVersion++;
            ReviewVersion++;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (value)
                ignored.Remove(id);
            else
                ignored.Add(id);

            return false;
        }
    }

    internal IEnumerable<(ulong Id, string Title)> IgnoredEntries()
    {
        if (ignored.Count == 0)
            return [];

        var titles = new Dictionary<ulong, string>(ignored.Count);
        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (!member.IsCollection && ignored.Contains(member.Id))
                    titles.TryAdd(member.Id, member.Title);

        foreach (var change in changes.Values)
            foreach (var delta in change.Mods)
                if (ignored.Contains(delta.Mod.Id))
                    titles.TryAdd(delta.Mod.Id, delta.Mod.Title);

        return ignored.Select(id => (Id: id, Title: titles.GetValueOrDefault(id)))
            .OrderBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Id);
    }

    internal IReadOnlyList<WorkshopCollection> All => collections;
    internal IReadOnlyList<CollectionListEntry> Entries => entries ??= BuildEntries();

    internal WorkshopCollection Get(ulong id) => collectionsById.GetValueOrDefault(id);

    internal int UnfollowedCount => unfollowed.Length;

    internal WorkshopCollection GetUnfollowed(ulong id) => unfollowedById.GetValueOrDefault(id);

    internal void FollowPreset(IEnumerable<ulong> ids)
    {
        foreach (var id in ids)
            if (GetUnfollowed(id) == null)
                Follow(id);
    }

    internal void Follow(ulong id)
    {
        if (LoadError != null || Get(id) != null)
            return;

        var archived = GetUnfollowed(id);
        if (archived == null && IsChecking(id))
            return;

        var preview = previews.FindIndex(entry => entry.Id == id);
        if (archived == null && preview < 0)
        {
            Start(id, follow: true);

            return;
        }

        try
        {
            if (archived != null)
                Save([.. collections, archived], unfollowed.Where(entry => entry.Id != id).ToArray());
            else
            {
                Save([.. collections, previews[preview]]);
                RemovePreviewAt(preview);
            }

            errors.Remove(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors[id] = SnapshotSaveError;
        }
    }

    private IReadOnlyList<CollectionListEntry> BuildEntries()
    {
        var result = new List<CollectionListEntry>(previews.Count + collections.Length + unfollowed.Length);
        var listed = new Dictionary<ulong, int>();

        foreach (var preview in previews)
        {
            listed.Add(preview.Id, result.Count);
            result.Add(new(preview.Id, preview.Title, null, null, preview));
        }

        foreach (var collection in collections)
        {
            listed[collection.Id] = -1;
            result.Add(new(collection.Id, collection.Title, collection, null));
        }

        foreach (var collection in unfollowed)
            listed[collection.Id] = -1;

        foreach (var collection in collections)
            foreach (var member in collection.Members)
            {
                if (!member.IsCollection || !member.Available)
                    continue;

                if (listed.TryAdd(member.Id, -1))
                    result.Add(new(member.Id, member.Title, null, collection));
                else if (listed[member.Id] is >= 0 and var previewIndex)
                {
                    result[previewIndex] = result[previewIndex] with { SuggestedBy = collection };
                    listed[member.Id] = -1;
                }
            }

        foreach (var collection in unfollowed)
            result.Add(new(collection.Id, collection.Title, null, null, collection, Unfollowed: true));

        return result;
    }

    internal bool Unfollow(ulong id)
    {
        if (Get(id) is not { } collection)
            return false;

        try
        {
            Save(collections.Where(entry => entry.Id != id).ToArray(), [.. unfollowed, collection]);
            DiscardLookup(id);
            changes.Remove(id);
            errors.Remove(id);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors[id] = SnapshotSaveError;

            return false;
        }
    }

    private void Save(WorkshopCollection[] next, WorkshopCollection[] nextUnfollowed = null,
        IReadOnlyDictionary<ulong, CollectionChange> reviewUpdates = null)
    {
        nextUnfollowed ??= unfollowed;
        SaveCollections(path, next.Select(SavedFollowed)
            .Concat(nextUnfollowed.Select(entry => new SavedCollection(entry.Id, entry.Title, entry.Members, Unfollowed: true))));
        if (!ReferenceEquals(collections, next))
        {
            followedModSources = null;
            collections = next;
            collectionsById.Clear();
            foreach (var collection in collections)
                collectionsById.Add(collection.Id, collection);
            entries = null;
        }

        if (!ReferenceEquals(unfollowed, nextUnfollowed))
        {
            unfollowed = nextUnfollowed;
            unfollowedById.Clear();
            foreach (var collection in unfollowed)
                unfollowedById.Add(collection.Id, collection);
            entries = null;
        }

        if (reviewUpdates != null)
            foreach (var (id, change) in reviewUpdates)
                if (change == null)
                    changes.Remove(id);
                else
                    changes[id] = change;

        ReviewVersion++;

        SavedCollection SavedFollowed(WorkshopCollection entry)
        {
            var change = reviewUpdates != null && reviewUpdates.TryGetValue(entry.Id, out var update)
                ? update : changes.GetValueOrDefault(entry.Id);
            var baseline = change?.Before;
            return new(entry.Id, entry.Title, entry.Members,
                Reviewed: baseline == null || CollectionChange.SameSnapshot(baseline, entry) ? null
                    : new(baseline.Title, baseline.Members),
                PendingRemovals: change?.PendingRemovals);
        }
    }
}
