using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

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

internal readonly record struct CollectionListEntry(ulong Id, string Title, WorkshopCollection Followed, string SuggestedBy);

internal sealed class CollectionProfile
{
    private sealed class Lookup(bool follow)
    {
        internal readonly bool Follow = follow;
        internal volatile string Progress = "Checking the Steam Workshop…";
        internal Task<WorkshopCollection> Task;
    }

    private readonly string path;
    private readonly string ignoredPath;
    private readonly HashSet<ulong> ignored = new();
    private readonly Func<ulong, Task<WorkshopCollection>> fetch;
    private readonly Dictionary<ulong, Lookup> requests = new();
    private readonly List<WorkshopCollection> previews = new();
    private IReadOnlyList<CollectionListEntry> entries;
    private readonly Dictionary<ulong, string> errors = new();
    private readonly Dictionary<ulong, CollectionChange> changes = new();
    private WorkshopCollection[] collections = [];
    private int newAnnouncements;

    internal CollectionProfile(string path, Func<ulong, Task<WorkshopCollection>> fetch = null)
    {
        this.path = path;
        ignoredPath = Path.ChangeExtension(path, ".ignored.json");
        this.fetch = fetch;
        try
        {
            using var file = File.OpenRead(path);
            collections = JsonSerializer.Deserialize<WorkshopCollection[]>(file) ?? throw new JsonException();
            if (collections.Any(entry => entry?.Title == null || entry.Id == 0 || entry.Members == null ||
                entry.Members.Any(member => member?.Title == null || member.Id == 0)) ||
                collections.Select(entry => entry.Id).Distinct().Count() != collections.Length)
                throw new JsonException();
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            collections = [];
            LoadError = "Could not read saved Collections. Check the profile’s Config/Collections.json and restart.";
        }

        try
        {
            using var file = File.OpenRead(ignoredPath);
            ignored = JsonSerializer.Deserialize<HashSet<ulong>>(file) ?? throw new JsonException();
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

    internal bool SetIgnored(ulong id, bool value)
    {
        if (IgnoreLoadError != null)
            return false;
        if (!(value ? ignored.Add(id) : ignored.Remove(id)))
            return true;
        try
        {
            SaveFile(ignoredPath, ignored);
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

    internal IReadOnlyList<WorkshopCollection> All => collections;
    internal IReadOnlyList<CollectionListEntry> Entries => entries ??= BuildEntries();
    internal WorkshopCollection Get(ulong id) => Array.Find(collections, entry => entry.Id == id);
    internal string Error(ulong id) => errors.GetValueOrDefault(id);
    internal CollectionChange Change(ulong id) => changes.GetValueOrDefault(id);
    internal IReadOnlyDictionary<ulong, CollectionChange> Changes => changes;

    internal IEnumerable<(ulong Id, bool Subscribe)> BulkSubscriptions(ulong collectionId = 0)
    {
        var yielded = new HashSet<ulong>();
        HashSet<ulong> stillListed = null;
        foreach (var (id, change) in changes)
        {
            if (collectionId != 0 && collectionId != id)
                continue;
            foreach (var mod in change.Mods)
            {
                var modId = mod.Mod.Id;
                if (mod.Subscription is not { } subscribe || yielded.Contains(modId))
                    continue;
                if (subscribe ? IsIgnored(modId) : (stillListed ??= FollowedModIds()).Contains(modId))
                    continue;
                yielded.Add(modId);
                yield return (modId, subscribe);
            }
        }
    }

    private HashSet<ulong> FollowedModIds() => collections.SelectMany(collection => collection.Members)
        .Where(member => !member.IsCollection).Select(member => member.Id).ToHashSet();
    internal bool IsChecking(ulong id) => requests.ContainsKey(id);

    internal string Progress(ulong id) => requests.GetValueOrDefault(id)?.Progress;

    internal void Check(ulong id)
    {
        if (Get(id) == null && !previews.Exists(entry => entry.Id == id))
            Start(id, follow: false);
    }

    internal void Recheck(ulong id)
    {
        if (Get(id) != null)
            Start(id, follow: false);
    }

    internal void Follow(ulong id)
    {
        if (LoadError != null || Get(id) != null || IsChecking(id))
            return;
        var preview = previews.FindIndex(entry => entry.Id == id);
        if (preview < 0)
        {
            Start(id, follow: true);
            return;
        }

        try
        {
            Save([..collections, previews[preview]]);
            previews.RemoveAt(preview);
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
        var lookup = new Lookup(follow);
        lookup.Task = fetch == null ? WorkshopCollections.Fetch(id, progress => lookup.Progress = progress) : fetch(id);
        requests.Add(id, lookup);
    }

    private IReadOnlyList<CollectionListEntry> BuildEntries()
    {
        var result = new List<CollectionListEntry>(previews.Count + collections.Length);
        var listed = new HashSet<ulong>();
        foreach (var preview in previews)
        {
            listed.Add(preview.Id);
            result.Add(new(preview.Id, preview.Title, null, null));
        }
        foreach (var collection in collections)
        {
            listed.Add(collection.Id);
            result.Add(new(collection.Id, collection.Title, collection, null));
        }
        foreach (var collection in collections)
            foreach (var member in collection.Members)
                if (member.IsCollection && member.Available && listed.Add(member.Id))
                    result.Add(new(member.Id, member.Title, null, collection.Title));
        return result;
    }

    internal void Update()
    {
        if (requests.Count == 0)
            return;
        while (true)
        {
            ulong id = 0;
            foreach (var request in requests)
            {
                if (!request.Value.Task.IsCompleted)
                    continue;
                id = request.Key;
                break;
            }
            if (id == 0)
                return;
            requests.Remove(id, out var completed);
            try
            {
                var current = completed.Task.GetAwaiter().GetResult();
                var previous = Get(id);
                if (previous == null)
                {
                    if (completed.Follow)
                        Save([..collections, current]);
                    else
                    {
                        previews.Insert(0, current);
                        entries = null;
                    }
                }
                else if (previous.Title != current.Title || !previous.Members.AsSpan().SequenceEqual(current.Members))
                {
                    var change = CollectionChange.Between(Change(id)?.Before ?? previous, current);
                    Save(collections.Select(entry => entry.Id == id ? current : entry).ToArray());
                    if (change == null)
                        changes.Remove(id);
                    else
                    {
                        changes[id] = change;
                        newAnnouncements++;
                    }
                }
            }
            catch (InvalidDataException exception)
            {
                errors[id] = exception.Message;
            }
            catch (OperationCanceledException)
            {
                errors[id] = "The Workshop request timed out.";
            }
            catch (HttpRequestException)
            {
                errors[id] = "Could not reach the Steam Workshop.";
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                errors[id] = "Steam returned invalid Workshop data.";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                errors[id] = "Could not save the collection snapshot.";
            }
        }
    }

    internal int TakeAnnouncements()
    {
        if (requests.Count != 0)
            return 0;
        var count = newAnnouncements;
        newAnnouncements = 0;
        return count;
    }

    internal bool Unfollow(ulong id)
    {
        try
        {
            Save(collections.Where(entry => entry.Id != id).ToArray());
            changes.Remove(id);
            errors.Remove(id);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors[id] = "Could not save the collection snapshot.";
            return false;
        }
    }

    private void Save(WorkshopCollection[] next)
    {
        SaveFile(path, next);
        collections = next;
        entries = null;
    }

    private static void SaveFile<T>(string path, T next)
    {
        var temporary = path + ".tmp";
        using (var file = File.Create(temporary))
            JsonSerializer.Serialize(file, next);
        File.Move(temporary, path, overwrite: true);
    }
}
