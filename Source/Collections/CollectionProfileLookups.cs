using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Collections;

internal sealed partial class CollectionProfile
{
    private sealed class Lookup(ulong id, bool follow)
    {
        internal readonly ulong Id = id;
        internal readonly bool Follow = follow;
        internal volatile string Progress = "Waiting for a Workshop lookup…";
        internal Task<WorkshopCollection> Task;
        internal bool DiscardResult;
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

    private void Start(ulong id, bool follow)
    {
        if (LoadError != null || requests.ContainsKey(id))
            return;

        errors.Remove(id);
        var lookup = new Lookup(id, follow);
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

        if (lookup.Task == null)
            requests.Remove(id);
        else
            lookup.DiscardResult = true;
    }

    internal void Update()
    {
        List<(WorkshopCollection Current, WorkshopCollection Previous, CollectionChange Change)> pending = null;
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

                    var change = CollectionChange.Between(reviewed[id], current);
                    (pending ??= new(MaxConcurrentLookups)).Add((current, previous, change));
                }
                else if (lookup.Follow)
                {
                    (pending ??= new(MaxConcurrentLookups)).Add((current, null, null));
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

        if (pending != null)
            SaveCompletedLookups(pending, additions);
        if (completed)
            StartQueuedLookups();
    }

    private void SaveCompletedLookups(
        List<(WorkshopCollection Current, WorkshopCollection Previous, CollectionChange Change)> pending, int additions)
    {
        var next = new WorkshopCollection[collections.Length + additions];
        collections.CopyTo(next, 0);
        var append = collections.Length;
        foreach (var (current, previous, _) in pending)
            next[previous == null ? append++ : Array.IndexOf(collections, previous)] = current;

        try
        {
            Save(next);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            foreach (var (current, _, _) in pending)
                errors[current.Id] = SnapshotSaveError;
            return;
        }

        foreach (var (current, previous, change) in pending)
        {
            if (previous != null)
                SetReviewChange(current.Id, change);
            errors.Remove(current.Id);
        }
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
