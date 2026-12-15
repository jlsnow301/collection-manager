using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Collections;

internal sealed partial class CollectionProfile
{
    private sealed class Lookup(ulong id, bool follow, bool startup)
    {
        internal readonly ulong Id = id;
        internal readonly bool Follow = follow;
        internal volatile string Progress = "Waiting for a Workshop lookup…";
        internal Task<WorkshopCollection> Task;
        internal bool DiscardResult;
        internal readonly bool Startup = startup;
    }

    private const int MaxConcurrentLookups = 4;
    private const int MaxPreviews = 100;
    private const int MaxPreviewMemberBudget = 20000;
    private const string SnapshotSaveError = "Could not save the collection snapshot.";
    private readonly Func<ulong, Task<WorkshopCollection>> fetch;
    private readonly Dictionary<ulong, Lookup> requests = new();
    private readonly Queue<Lookup> queuedRequests = new();
    private readonly List<Lookup> activeRequests = new(MaxConcurrentLookups);
    private readonly List<WorkshopCollection> previews = new();
    private readonly Dictionary<ulong, string> errors = new();
    private ulong? selectedPreviewId;
    private ulong? lookupPreviewId;
    private long previewMemberCount;
    private readonly List<(WorkshopCollection Current, WorkshopCollection Previous)> pending = new();
    private long flushAt;

    internal string Error(ulong id) => errors.GetValueOrDefault(id);
    internal bool IsChecking(ulong id) => requests.ContainsKey(id);
    internal string Progress(ulong id) => requests.GetValueOrDefault(id)?.Progress;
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

    private void Start(ulong id, bool follow, bool startup = false)
    {
        if (LoadError != null || requests.ContainsKey(id))
            return;

        errors.Remove(id);
        var lookup = new Lookup(id, follow, startup);
        requests.Add(id, lookup);
        queuedRequests.Enqueue(lookup);
        StartQueuedLookups();
    }

    private void StartQueuedLookups()
    {
        while (activeRequests.Count < MaxConcurrentLookups && queuedRequests.TryDequeue(out var lookup))
        {
            if (!ReferenceEquals(requests.GetValueOrDefault(lookup.Id), lookup))
                continue;

            lookup.Progress = "Checking the Steam Workshop…";
            try
            {
                lookup.Task = fetch == null
                    ? WorkshopCollections.Fetch(lookup.Id, progress => lookup.Progress = progress)
                    : fetch(lookup.Id);
            }
            catch (Exception exception)
            {
                lookup.Task = Task.FromException<WorkshopCollection>(exception);
            }
            activeRequests.Add(lookup);
        }
    }

    private void DiscardLookup(ulong id)
    {
        if (!requests.TryGetValue(id, out var lookup))
            return;

        if (lookup.Task == null || pending.RemoveAll(pair => pair.Current.Id == id) != 0)
            requests.Remove(id);
        else
            lookup.DiscardResult = true;
    }

    internal void Update() => Update(Environment.TickCount64);

    internal void Update(long now)
    {
        var flush = false;
        var additions = 0;
        var completed = false;

        for (var index = 0; index < activeRequests.Count; index++)
        {
            var lookup = activeRequests[index];
            if (!lookup.Task.IsCompleted)
                continue;

            completed = true;
            activeRequests.RemoveAt(index--);
            var id = lookup.Id;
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
                if (previous != null)
                {
                    if (CollectionChange.SameSnapshot(previous, current))
                        continue;

                    if (pending.Count == 0)
                        flushAt = now + 250;
                    flush |= !lookup.Startup;
                    pending.Add((current, previous));
                    requests.Add(id, lookup);
                }
                else if (lookup.Follow)
                {
                    pending.Add((current, null));
                    flush = true;
                    additions++;
                }
                else
                {
                    previews.Insert(0, current);
                    previewMemberCount += current.Members.Length;
                    TrimPreviews(id);
                    errors.Remove(id);
                    entries = null;
                }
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
                    IOException or UnauthorizedAccessException => SnapshotSaveError,
                    _ => "Steam returned invalid Workshop data."
                };
            }
        }

        if (pending.Count != 0 && (flush || now >= flushAt || requests.Count == pending.Count))
        {
            foreach (var (current, _) in pending)
                requests.Remove(current.Id);
            SaveCompletedLookups(pending, additions);
            pending.Clear();
        }
        if (completed)
            StartQueuedLookups();
    }

    private IReadOnlyList<WorkshopMember> PendingRemovals(CollectionChange previous, WorkshopCollection current)
    {
        if (previous == null || previous.PendingRemovals == null && (ignored.Count == 0 || previous.Added == 0))
            return null;

        HashSet<ulong> currentMods = null;
        List<WorkshopMember> removed = null;
        if (previous.PendingRemovals != null)
            foreach (var member in previous.PendingRemovals)
                KeepIfMissing(member);

        if (ignored.Count != 0 && previous.Added != 0)
            foreach (var change in previous.Mods)
                if (change.Before == null && IsIgnored(change.Mod.Id))
                    KeepIfMissing(change.Mod);

        return removed;

        void KeepIfMissing(WorkshopMember member)
        {
            currentMods ??= current.Members.Where(item => !item.IsCollection).Select(item => item.Id).ToHashSet();
            if (!currentMods.Contains(member.Id))
                (removed ??= new()).Add(member);
        }
    }

    private void SaveCompletedLookups(
        List<(WorkshopCollection Current, WorkshopCollection Previous)> pending, int additions)
    {
        var next = new WorkshopCollection[collections.Length + additions];
        collections.CopyTo(next, 0);
        var append = collections.Length;
        Dictionary<ulong, CollectionChange> updates = null;
        foreach (var (current, previous) in pending)
        {
            next[previous == null ? append++ : Array.IndexOf(collections, previous)] = current;
            if (previous == null)
                continue;

            var change = changes.GetValueOrDefault(current.Id);
            var baseline = change?.Before ?? previous;
            (updates ??= new()).Add(current.Id, CollectionChange.Between(baseline, current, PendingRemovals(change, current)));
        }

        try
        {
            Save(next, reviewUpdates: updates);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            foreach (var (current, _) in pending)
                errors[current.Id] = SnapshotSaveError;
            return;
        }

        foreach (var (current, _) in pending)
            errors.Remove(current.Id);
    }

    private void TrimPreviews(ulong newestId)
    {
        while (previews.Count > MaxPreviews || previewMemberCount > MaxPreviewMemberBudget)
        {
            var index = previews.FindLastIndex(preview => preview.Id != selectedPreviewId &&
                preview.Id != lookupPreviewId && preview.Id != newestId);
            if (index < 0)
                return;

            RemovePreviewAt(index);
        }
    }

    private void RemovePreviewAt(int index)
    {
        previewMemberCount -= previews[index].Members.Length;
        previews.RemoveAt(index);
    }
}
