using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Collections;

internal readonly record struct ModChange(WorkshopMember Before, WorkshopMember After)
{
    internal WorkshopMember Mod => After ?? Before;
    internal bool? Subscription => Before == null && After.Available ? true : After == null ? false : null;
}

internal readonly record struct ReviewDelta(ulong CollectionId, ModChange Change);

internal sealed record ReviewMod(WorkshopMember Mod, ReviewDelta[] Deltas, bool? Subscription,
    string Summary, string Protection);

internal sealed record CollectionChange(WorkshopCollection Before, WorkshopCollection After,
    IReadOnlyList<ModChange> Mods, int Added, int Removed, bool Reordered, bool NestedChanged)
{
    internal string Details { get; } = string.Join(" · ", Notes(Before, After, Reordered, NestedChanged));

    private static IEnumerable<string> Notes(WorkshopCollection before, WorkshopCollection after, bool reordered, bool nestedChanged)
    {
        if (before.Title != after.Title) yield return $"Previously: {before.Title}";

        if (reordered) yield return "Order changed";

        if (nestedChanged) yield return "Nested collections changed";
    }

    internal static CollectionChange Between(WorkshopCollection before, WorkshopCollection after)
    {
        if (before.Title == after.Title && before.Members.AsSpan().SequenceEqual(after.Members))
            return null;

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

        var reordered = !before.Members.Select(Key).Where(current.ContainsKey)
            .SequenceEqual(after.Members.Select(Key).Where(previous.ContainsKey));
        var nestedChanged = !before.Members.Where(member => member.IsCollection)
            .SequenceEqual(after.Members.Where(member => member.IsCollection));

        return new(before, after, mods, added, removed, reordered, nestedChanged);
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

internal readonly record struct CollectionListEntry(ulong Id, string Title, WorkshopCollection Followed, WorkshopCollection SuggestedBy,
    WorkshopCollection Preview = null, bool Unfollowed = false);

internal sealed class CollectionProfile
{
    private sealed record SavedSnapshot(string Title, WorkshopMember[] Members);

    private sealed record SavedCollection(ulong Id, string Title, WorkshopMember[] Members,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unfollowed = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedSnapshot Reviewed = null)
    {
        internal WorkshopCollection Snapshot() => new(Id, Title, Members);

        internal WorkshopCollection ReviewedSnapshot() => new(Id, Reviewed.Title, Reviewed.Members);
    }

    private sealed record IgnoredSource(ulong Id, string Title);
    private sealed record SavedIgnored(HashSet<ulong> Ids, Dictionary<ulong, IgnoredSource> Sources);

    private sealed class Lookup(bool follow)
    {
        internal readonly bool Follow = follow;
        internal volatile string Progress = "Checking the Steam Workshop…";
        internal Task<WorkshopCollection> Task;
        internal bool DiscardResult;
    }

    private const int MaxConcurrentLookups = 4;
    private const int MaxPreviews = 100;
    private const int MaxPreviewMemberBudget = 20000;
    private readonly string path;
    private readonly string ignoredPath;
    private readonly HashSet<ulong> ignored = new();
    private readonly Dictionary<ulong, IgnoredSource> ignoredSources = new();
    private readonly Func<ulong, Task<WorkshopCollection>> fetch;
    private readonly Dictionary<ulong, Lookup> requests = new();
    private readonly Queue<ulong> queuedRequests = new();
    private readonly List<WorkshopCollection> previews = new();
    private readonly Dictionary<ulong, WorkshopCollection> collectionsById = new();
    private readonly Dictionary<ulong, WorkshopCollection> unfollowedById = new();
    private IReadOnlyList<CollectionListEntry> entries;
    private ulong? selectedPreviewId;
    private ulong? lookupPreviewId;
    private readonly List<ulong> activeRequestIds = new(MaxConcurrentLookups);
    private long previewMemberCount;
    private readonly Dictionary<ulong, string> errors = new();
    private readonly Dictionary<ulong, CollectionChange> changes = new();
    private Dictionary<ulong, WorkshopCollection> reviewed = new();
    private readonly HashSet<ulong> pendingAnnouncements = new();
    private readonly HashSet<ReviewDelta> ignoredChanges = new();
    internal int ReviewVersion { get; private set; }
    internal long IgnoreVersion { get; private set; }
    private WorkshopCollection[] collections = [];
    private WorkshopCollection[] unfollowed = [];

    internal CollectionProfile(string path, Func<ulong, Task<WorkshopCollection>> fetch = null)
    {
        this.path = path;
        ignoredPath = Path.ChangeExtension(path, ".ignored.json");
        this.fetch = fetch;
        try
        {
            using var file = File.OpenRead(path);
            var saved = JsonSerializer.Deserialize<SavedCollection[]>(file) ?? throw new JsonException();
            if (saved.Any(entry => entry == null || entry.Id == 0 || !ValidSnapshot(entry.Title, entry.Members) ||
                entry.Reviewed is { } baseline && !ValidSnapshot(baseline.Title, baseline.Members)) ||
                saved.Select(entry => entry.Id).Distinct().Count() != saved.Length)
                throw new JsonException();

            collections = saved.Where(entry => !entry.Unfollowed).Select(entry => entry.Snapshot()).ToArray();
            unfollowed = saved.Where(entry => entry.Unfollowed).Select(entry => entry.Snapshot()).ToArray();
            reviewed = saved.Where(entry => !entry.Unfollowed).ToDictionary(entry => entry.Id,
                entry => entry.Reviewed == null ? entry.Snapshot() : entry.ReviewedSnapshot());

            foreach (var collection in collections)
                collectionsById.Add(collection.Id, collection);

            foreach (var collection in unfollowed)
                unfollowedById.Add(collection.Id, collection);

            foreach (var collection in collections)
                if (CollectionChange.Between(reviewed[collection.Id], collection) is { } change)
                    changes.Add(collection.Id, change);
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LoadError = "Could not read saved Collections. Check the profile’s Config/Collections.json and restart.";
        }

        try
        {
            using var file = File.OpenRead(ignoredPath);
            using var document = JsonDocument.Parse(file);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
                ignored.UnionWith(document.RootElement.Deserialize<HashSet<ulong>>() ?? throw new JsonException());
            else if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                var saved = document.RootElement.Deserialize<SavedIgnored>() ?? throw new JsonException();
                if (saved.Ids == null || saved.Sources == null || saved.Ids.Contains(0) ||
                    saved.Sources.Any(entry => !saved.Ids.Contains(entry.Key) || entry.Value == null ||
                        entry.Value.Id == 0 || entry.Value.Title == null))
                    throw new JsonException();

                ignored.UnionWith(saved.Ids);

                foreach (var source in saved.Sources)
                    ignoredSources.Add(source.Key, source.Value);
            }
            else
                throw new JsonException();
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            IgnoreLoadError = "Could not read ignored mods. Check Config/Collections.ignored.json and restart.";
        }

        foreach (var collection in collections)
            Recheck(collection.Id);
    }

    internal string LoadError { get; }
    internal string IgnoreLoadError { get; }

    internal bool IsIgnored(ulong id) => ignored.Contains(id);

    internal bool AllowsSubscription(ulong id) => IgnoreLoadError == null && !IsIgnored(id);

    internal IReadOnlyCollection<ulong> IgnoredMods => ignored;

    internal bool SetIgnored(ulong id, bool value, WorkshopCollection source = null)
    {
        if (IgnoreLoadError != null)
            return false;

        var wasIgnored = ignored.Contains(id);
        ignoredSources.TryGetValue(id, out var previousSource);
        var nextSource = value && source is { Id: > 0, Title: not null }
            ? new IgnoredSource(source.Id, source.Title)
            : value ? previousSource : null;
        if (wasIgnored == value && Equals(previousSource, nextSource))
            return true;

        if (value)
            ignored.Add(id);
        else
            ignored.Remove(id);

        if (nextSource == null)
            ignoredSources.Remove(id);
        else
            ignoredSources[id] = nextSource;

        try
        {
            SaveFile(ignoredPath, new SavedIgnored(ignored, ignoredSources));
            IgnoreVersion++;
            ReviewVersion++;

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (wasIgnored)
                ignored.Add(id);
            else
                ignored.Remove(id);

            if (previousSource == null)
                ignoredSources.Remove(id);
            else
                ignoredSources[id] = previousSource;

            return false;
        }
    }

    internal IEnumerable<(ulong Id, string Title, string Source)> IgnoredEntries()
    {
        var titles = new Dictionary<ulong, string>();

        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (!member.IsCollection)
                    titles.TryAdd(member.Id, member.Title);

        foreach (var change in changes.Values)
            foreach (var delta in change.Mods)
                if (!delta.Mod.IsCollection)
                    titles.TryAdd(delta.Mod.Id, delta.Mod.Title);

        return ignored.Select(id => (
                Id: id,
                Title: titles.GetValueOrDefault(id),
                Source: ignoredSources.GetValueOrDefault(id)?.Title))
            .OrderBy(entry => entry.Source, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Id);
    }

    internal IReadOnlyList<WorkshopCollection> All => collections;
    internal IReadOnlyList<CollectionListEntry> Entries => entries ??= BuildEntries();

    internal WorkshopCollection Get(ulong id) => collectionsById.GetValueOrDefault(id);

    internal int UnfollowedCount => unfollowed.Length;

    internal WorkshopCollection GetUnfollowed(ulong id) => unfollowedById.GetValueOrDefault(id);

    internal string Error(ulong id) => errors.GetValueOrDefault(id);

    internal CollectionChange Change(ulong id) => changes.GetValueOrDefault(id);

    internal IReadOnlyDictionary<ulong, CollectionChange> Changes => changes;

    internal bool MarkReviewed(IReadOnlyList<WorkshopCollection> snapshots, bool all, out bool stale)
    {
        stale = false;
        if (snapshots == null || snapshots.Count == 0 || all && snapshots.Count != changes.Count ||
            !all && snapshots.Count != 1)
        {
            stale = true;

            return false;
        }

        var baselines = new Dictionary<ulong, WorkshopCollection>(snapshots.Count);

        foreach (var snapshot in snapshots)
        {
            if (snapshot == null || !changes.TryGetValue(snapshot.Id, out var change) ||
                !ReferenceEquals(change.After, snapshot) || !ReferenceEquals(Get(snapshot.Id), snapshot) ||
                !baselines.TryAdd(snapshot.Id, snapshot))
            {
                stale = true;

                return false;
            }
        }

        if (all && changes.Keys.Any(id => !baselines.ContainsKey(id)))
        {
            stale = true;

            return false;
        }

        try
        {
            Save(collections, baselineOverrides: baselines);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (var id in baselines.Keys)
        {
            changes.Remove(id);
            pendingAnnouncements.Remove(id);
            ignoredChanges.RemoveWhere(delta => delta.CollectionId == id);
        }

        return true;
    }

    internal void SetChangeIgnored(ReviewMod row, bool value)
    {
        foreach (var delta in row.Deltas)
        {
            if (value)
                ignoredChanges.Add(delta);
            else
                ignoredChanges.Remove(delta);
        }

        ReviewVersion++;
    }

    internal WorkshopMember FindReviewMod(ulong id)
    {
        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (!member.IsCollection && member.Id == id)
                    return member;

        foreach (var change in changes.Values)
            foreach (var delta in change.Mods)
                if (delta.Mod.Id == id)
                    return delta.Mod;

        return null;
    }

    internal IEnumerable<ReviewMod> ReviewMods(ulong collectionId = 0, bool dismissed = false)
    {
        var followedBy = new Dictionary<ulong, string>();

        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (!member.IsCollection)
                    followedBy.TryAdd(member.Id, collection.Title);

        var deltas = changes.Where(entry => collectionId == 0 || entry.Key == collectionId)
            .SelectMany(entry => entry.Value.Mods.Select(change => new ReviewDelta(entry.Key, change)))
            .Where(delta => ignoredChanges.Contains(delta) == dismissed);

        foreach (var group in deltas.GroupBy(delta => delta.Change.Mod.Id))
        {
            var entries = group.ToArray();
            var added = entries.Any(delta => delta.Change.Before == null);
            var removed = entries.Any(delta => delta.Change.After == null);
            var mod = entries.FirstOrDefault(delta => delta.Change.After != null).Change.Mod ?? entries[0].Change.Mod;
            var protection = removed ? followedBy.GetValueOrDefault(group.Key) : null;
            bool? subscription = null;
            if (!dismissed)
            {
                if (added && AllowsSubscription(group.Key) && entries.Any(delta => delta.Change.Subscription == true))
                    subscription = true;
                else if (!added && removed && protection == null)
                    subscription = false;
            }

            var updated = entries.Any(delta => delta.Change.Before != null && delta.Change.After != null);
            var summary = added && removed ? "+ Added · − Removed" : added ? "+ Added" : removed ? "− Removed" : "Updated";
            if (updated && (added || removed))
                summary += " · Updated";

            yield return new(mod, entries, subscription, summary, protection);
        }
    }

    internal bool IsChecking(ulong id) => requests.ContainsKey(id);

    internal string Progress(ulong id) => requests.GetValueOrDefault(id)?.Progress;

    internal WorkshopCollection Preview(ulong id) => previews.Find(entry => entry.Id == id);

    internal void SetSelectedPreview(ulong? id) => selectedPreviewId = id;

    internal void SetLookupPreview(ulong? id) => lookupPreviewId = id;

    internal void Check(ulong id)
    {
        if (Get(id) == null && GetUnfollowed(id) == null && !previews.Exists(entry => entry.Id == id))
            Start(id, follow: false);
    }

    internal void Recheck(ulong id)
    {
        if (Get(id) != null)
            Start(id, follow: false);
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
                Save([..collections, archived], unfollowed.Where(entry => entry.Id != id).ToArray());
            else
            {
                Save([..collections, previews[preview]]);
                previewMemberCount -= previews[preview].Members.Length;
                previews.RemoveAt(preview);
            }

            errors.Remove(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors[id] = "Could not save the collection snapshot.";
        }
    }

    private void Start(ulong id, bool follow)
    {
        if (LoadError != null || requests.ContainsKey(id))
            return;

        errors.Remove(id);
        var lookup = new Lookup(follow) { Progress = "Waiting for a Workshop lookup…" };
        requests.Add(id, lookup);
        queuedRequests.Enqueue(id);
        StartQueuedLookups();
    }

    private void StartQueuedLookups()
    {
        while (activeRequestIds.Count < MaxConcurrentLookups && queuedRequests.TryDequeue(out var id))
        {
            if (!requests.TryGetValue(id, out var lookup) || lookup.Task != null)
                continue;

            lookup.Progress = "Checking the Steam Workshop…";
            try
            {
                lookup.Task = fetch == null
                    ? WorkshopCollections.Fetch(id, progress => lookup.Progress = progress)
                    : fetch(id);
            }
            catch (Exception exception)
            {
                lookup.Task = Task.FromException<WorkshopCollection>(exception);
            }
            activeRequestIds.Add(id);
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

    internal void Update()
    {
        if (requests.Count == 0)
            return;

        var hasCompleted = false;

        foreach (var id in activeRequestIds)
            if (requests[id].Task.IsCompleted)
            {
                hasCompleted = true;
                break;
            }

        if (!hasCompleted)
            return;

        var completedResults = new List<(ulong Id, Lookup Lookup, WorkshopCollection Current, bool Tracked, bool Changed, CollectionChange Change)>(MaxConcurrentLookups);

        for (var index = 0; index < activeRequestIds.Count; index++)
        {
            var id = activeRequestIds[index];
            var lookup = requests[id];
            if (!lookup.Task.IsCompleted)
                continue;

            activeRequestIds.RemoveAt(index--);
            requests.Remove(id);
            if (lookup.DiscardResult)
            {
                _ = lookup.Task.Exception;
                continue;
            }

            try
            {
                var current = lookup.Task.GetAwaiter().GetResult();
                if (current == null || current.Id != id)
                    throw new InvalidDataException("Steam returned an unexpected Workshop collection.");

                var previous = Get(id);
                var changed = previous != null && !SameSnapshot(previous, current);
                var change = changed ? CollectionChange.Between(reviewed[id], current) : null;
                completedResults.Add((id, lookup, current, previous != null, changed, change));
            }
            catch (Exception exception) when (exception is InvalidDataException or OperationCanceledException or
                HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or
                FormatException or IOException or UnauthorizedAccessException)
            {
                errors[id] = exception switch
                {
                    InvalidDataException => exception.Message,
                    OperationCanceledException => "The Workshop request timed out.",
                    HttpRequestException => "Could not reach the Steam Workshop.",
                    IOException or UnauthorizedAccessException => "Could not save the collection snapshot.",
                    _ => "Steam returned invalid Workshop data."
                };
            }
        }

        var changedTracked = completedResults.Where(result => result.Tracked && result.Changed).ToArray();
        var additions = completedResults.Where(result => !result.Tracked && result.Lookup.Follow).ToArray();
        var persisted = changedTracked.Length != 0 || additions.Length != 0;
        var saved = !persisted;
        if (persisted)
        {
            var replacements = changedTracked.ToDictionary(result => result.Id, result => result.Current);
            var next = new WorkshopCollection[collections.Length + additions.Length];

            for (var index = 0; index < collections.Length; index++)
                next[index] = replacements.GetValueOrDefault(collections[index].Id, collections[index]);

            for (var index = 0; index < additions.Length; index++)
                next[collections.Length + index] = additions[index].Current;

            try
            {
                Save(next);
                saved = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                foreach (var result in changedTracked)
                    errors[result.Id] = "Could not save the collection snapshot.";

                foreach (var result in additions)
                    errors[result.Id] = "Could not save the collection snapshot.";
            }
        }

        if (saved)
        {
            foreach (var result in changedTracked)
            {
                if (ignoredChanges.Count != 0)
                    ignoredChanges.RemoveWhere(delta => delta.CollectionId == result.Id &&
                        (result.Change == null || !result.Change.Mods.Contains(delta.Change)));

                if (result.Change == null)
                {
                    changes.Remove(result.Id);
                    pendingAnnouncements.Remove(result.Id);
                }
                else
                {
                    changes[result.Id] = result.Change;
                    pendingAnnouncements.Add(result.Id);
                }

                errors.Remove(result.Id);
            }

            foreach (var result in additions)
                errors.Remove(result.Id);
        }

        var addedPreview = false;

        foreach (var result in completedResults.Where(result => !result.Tracked && !result.Lookup.Follow))
        {
            previews.Insert(0, result.Current);
            previewMemberCount += result.Current.Members.Length;
            TrimPreviews(result.Id);
            errors.Remove(result.Id);
            addedPreview = true;
        }

        if (addedPreview)
            entries = null;

        StartQueuedLookups();
    }

    private void TrimPreviews(ulong newestId)
    {
        while (previews.Count > MaxPreviews || previewMemberCount > MaxPreviewMemberBudget)
        {
            var index = previews.FindLastIndex(preview => preview.Id != selectedPreviewId &&
                preview.Id != lookupPreviewId && preview.Id != newestId);
            if (index < 0)
                return;

            previewMemberCount -= previews[index].Members.Length;
            previews.RemoveAt(index);
        }
    }

    internal int TakeAnnouncements()
    {
        if (requests.Count != 0)
            return 0;

        var count = pendingAnnouncements.Count;
        pendingAnnouncements.Clear();

        return count;
    }

    internal bool Unfollow(ulong id)
    {
        if (Get(id) is not { } collection)
            return false;

        try
        {
            Save(collections.Where(entry => entry.Id != id).ToArray(), [..unfollowed, collection]);
            if (requests.TryGetValue(id, out var lookup))
                lookup.DiscardResult = true;

            changes.Remove(id);
            pendingAnnouncements.Remove(id);
            ignoredChanges.RemoveWhere(delta => delta.CollectionId == id);
            errors.Remove(id);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors[id] = "Could not save the collection snapshot.";

            return false;
        }
    }

    private void Save(WorkshopCollection[] next, WorkshopCollection[] nextUnfollowed = null,
        IReadOnlyDictionary<ulong, WorkshopCollection> baselineOverrides = null)
    {
        nextUnfollowed ??= unfollowed;
        var nextReviewed = next.ToDictionary(entry => entry.Id, entry =>
            baselineOverrides?.GetValueOrDefault(entry.Id) ?? reviewed.GetValueOrDefault(entry.Id) ?? entry);
        SaveFile(path, next.Select(entry => new SavedCollection(entry.Id, entry.Title, entry.Members,
                Reviewed: SameSnapshot(nextReviewed[entry.Id], entry) ? null
                    : new(nextReviewed[entry.Id].Title, nextReviewed[entry.Id].Members)))
            .Concat(nextUnfollowed.Select(entry => new SavedCollection(entry.Id, entry.Title, entry.Members, Unfollowed: true))));
        collections = next;
        unfollowed = nextUnfollowed;
        collectionsById.Clear();

        foreach (var collection in collections)
            collectionsById.Add(collection.Id, collection);

        unfollowedById.Clear();

        foreach (var collection in unfollowed)
            unfollowedById.Add(collection.Id, collection);

        reviewed = nextReviewed;
        entries = null;
        ReviewVersion++;
    }

    private static bool ValidSnapshot(string title, WorkshopMember[] members) => title != null && members != null &&
        members.All(member => member?.Title != null && member.Id != 0);

    private static bool SameSnapshot(WorkshopCollection left, WorkshopCollection right) => left.Id == right.Id &&
        left.Title == right.Title && left.Members.AsSpan().SequenceEqual(right.Members);

    private static void SaveFile<T>(string path, T next)
    {
        var temporary = path + ".tmp";
        using (var file = File.Create(temporary))
            JsonSerializer.Serialize(file, next);
        File.Move(temporary, path, overwrite: true);
    }
}
