using System;
using System.Collections.Generic;

namespace Collections;

internal sealed class SubscriptionQueue<TContext>(long firstDispatchAt, Func<TContext> defaultContext,
    Func<TContext, ulong, bool, string> localBlock) where TContext : class
{
    internal readonly record struct Request(ulong Id, bool Subscribe, TContext Context, Action Started, Func<bool> StillEligible);

    private const int AttemptsPerDispatch = 5;
    private const int DispatchIntervalMs = 100;
    private const int MaxPending = 20;
    private const int RequestTimeoutMs = 30000;

    private readonly Queue<Request> queued = new();
    private readonly Dictionary<ulong, bool> queuedActions = new();
    private readonly Dictionary<ulong, (bool Subscribe, IDisposable Callback, long Deadline)> pending = new();
    private readonly Dictionary<ulong, string> errors = new();
    private long lastDispatchAt = firstDispatchAt - DispatchIntervalMs;
    private long nextExpiry = long.MaxValue;
    private bool interruptionLogged;

    internal int Count => queued.Count;
    internal long Version { get; private set; }
    internal string Error(ulong id) => errors.GetValueOrDefault(id);

    internal string Status(ulong id) => pending.TryGetValue(id, out var request)
        ? request.Subscribe ? "Subscribing…" : "Unsubscribing…"
        : queuedActions.TryGetValue(id, out var subscribe)
            ? subscribe ? "Queued for subscription…" : "Queued for unsubscription…"
            : null;

    internal bool TryEnqueue(ulong id, bool subscribe, TContext context = null, Action started = null, Func<bool> stillEligible = null)
    {
        if (id == 0 || pending.ContainsKey(id) || queuedActions.ContainsKey(id))
            return false;

        context ??= defaultContext();
        if (localBlock(context, id, subscribe) != null)
            return false;

        queuedActions.Add(id, subscribe);
        queued.Enqueue(new(id, subscribe, context, started, stillEligible));
        Invalidate();
        return true;
    }

    internal void Dispatch<TCall>(long now, Func<bool> isOnline, Func<ulong, bool> isSubscribed,
        Func<Request, TCall?> start, Action<Request, TCall> track, Action<ulong, string> logInterruption) where TCall : struct
    {
        if (now >= nextExpiry)
        {
            nextExpiry = long.MaxValue;
            var online = isOnline();
            foreach (var (id, request) in pending)
            {
                if (request.Deadline > now)
                    nextExpiry = Math.Min(nextExpiry, request.Deadline);
                else
                    Complete(id, online && isSubscribed(id) == request.Subscribe
                        ? null : "Steam request timed out. Check your subscriptions before retrying.");
            }
        }

        if (queued.Count == 0)
        {
            interruptionLogged = false;
            return;
        }

        if (now < lastDispatchAt + DispatchIntervalMs)
            return;

        lastDispatchAt = now;
        for (var attempt = 0; attempt < AttemptsPerDispatch && pending.Count < MaxPending && queued.TryPeek(out var request); attempt++)
        {
            if (!isOnline())
            {
                Pause(request.Id, "Steam is offline");
                break;
            }

            if (pending.ContainsKey(request.Id) || localBlock(request.Context, request.Id, request.Subscribe) != null ||
                isSubscribed(request.Id) == request.Subscribe || request.StillEligible?.Invoke() == false)
            {
                RemoveQueued(request.Id);
                Invalidate();
                continue;
            }

            if (start(request) is not { } call)
            {
                if (!isOnline())
                {
                    Pause(request.Id, "Steam went offline while sending the request");
                    break;
                }

                errors[request.Id] = $"Steam could not start the {(request.Subscribe ? "subscription" : "unsubscription")}.";
                RemoveQueued(request.Id);
                Invalidate();
                continue;
            }

            RemoveQueued(request.Id);
            errors.Remove(request.Id);
            track(request, call);
            interruptionLogged = false;
            Invalidate();
            request.Started?.Invoke();
        }

        if (queued.Count == 0)
            interruptionLogged = false;

        void Pause(ulong id, string reason)
        {
            if (interruptionLogged)
                return;

            interruptionLogged = true;
            logInterruption(id, reason);
        }
    }

    internal void Track(ulong id, bool subscribe, IDisposable callback)
    {
        var deadline = lastDispatchAt + RequestTimeoutMs;
        pending.Add(id, (subscribe, callback, deadline));
        nextExpiry = Math.Min(nextExpiry, deadline);
    }

    internal void Complete(ulong id, string error)
    {
        if (!pending.Remove(id, out var request))
            return;

        request.Callback.Dispose();

        if (error != null)
            errors[id] = error;

        Invalidate();
    }

    internal void Invalidate() => Version++;

    private void RemoveQueued(ulong id)
    {
        queued.Dequeue();
        queuedActions.Remove(id);
    }
}
