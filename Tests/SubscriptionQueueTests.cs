using System;
using System.Collections.Generic;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SubscriptionRequest = Collections.SubscriptionQueue<object>.Request;

namespace Collections.Tests;

[TestClass]
public sealed class SubscriptionQueueTests
{
    [TestMethod]
    public void OfflinePauseRetainsFifoWithoutRepeatingTheWarning()
    {
        var driver = new QueueDriver { Online = false };
        driver.Queue.TryEnqueue(10, subscribe: false);
        driver.Queue.TryEnqueue(20, subscribe: true);
        driver.Subscribed.Add(10);
        var queuedVersion = driver.Queue.Version;

        driver.Dispatch(0);
        driver.Dispatch(100);

        driver.Attempts.Should().BeEmpty();
        driver.Pauses.Should().Equal((10UL, "Steam is offline"));
        driver.Queue.Count.Should().Be(2);
        driver.Queue.Version.Should().Be(queuedVersion);
        driver.Queue.Status(10).Should().Be("Queued for unsubscription…");

        driver.Online = true;
        driver.Dispatch(199);
        driver.Attempts.Should().BeEmpty();
        driver.Dispatch(200);

        driver.Attempts.Should().Equal(10UL, 20UL);
        driver.Queue.Count.Should().Be(0);
        driver.Queue.Status(10).Should().Be("Unsubscribing…");
        driver.Queue.Status(20).Should().Be("Subscribing…");
    }

    [TestMethod]
    public void SameAndOppositeActionsAreRejectedUntilThePendingRequestCompletes()
    {
        var driver = new QueueDriver();
        var duplicateStarted = false;
        var queue = driver.Queue;

        queue.TryEnqueue(0, subscribe: true).Should().BeFalse();
        queue.TryEnqueue(7, subscribe: true).Should().BeTrue();
        var queuedVersion = queue.Version;
        queue.TryEnqueue(7, subscribe: true, started: () => duplicateStarted = true).Should().BeFalse();
        queue.TryEnqueue(7, subscribe: false).Should().BeFalse();
        queue.Version.Should().Be(queuedVersion);

        driver.Dispatch(0);
        driver.Attempts.Should().Equal(7UL);
        duplicateStarted.Should().BeFalse();
        queue.TryEnqueue(7, subscribe: true).Should().BeFalse();
        queue.TryEnqueue(7, subscribe: false).Should().BeFalse();
        driver.Callbacks[7].Disposals.Should().Be(0);

        queue.Complete(7, null);
        driver.Callbacks[7].Disposals.Should().Be(1);
        queue.Status(7).Should().BeNull();
        queue.TryEnqueue(7, subscribe: false).Should().BeTrue();
    }

    [TestMethod]
    public void DispatchRechecksCurrentEligibilityAndSteamStateWithoutBlockingExplicitRemoval()
    {
        var driver = new QueueDriver();
        var reviewStillEligible = true;
        var eligibilityChecks = 0;
        var started = new List<ulong>();
        driver.Subscribed.UnionWith([1, 2]);
        driver.Queue.TryEnqueue(1, subscribe: false, started: () => started.Add(1), stillEligible: () =>
        {
            eligibilityChecks++;
            return reviewStillEligible;
        }).Should().BeTrue();
        driver.Queue.TryEnqueue(2, subscribe: false, started: () => started.Add(2));
        driver.Queue.TryEnqueue(3, subscribe: true, started: () => started.Add(3));
        driver.Queue.TryEnqueue(4, subscribe: true, started: () => started.Add(4));
        var queuedVersion = driver.Queue.Version;
        eligibilityChecks.Should().Be(0);

        reviewStillEligible = false;
        driver.Subscribed.Add(3);
        driver.Blocked.Add(4);
        driver.Dispatch(0);

        eligibilityChecks.Should().Be(1);
        driver.Attempts.Should().Equal(2UL);
        started.Should().Equal(2UL);
        driver.Queue.Count.Should().Be(0);
        driver.Queue.Status(1).Should().BeNull();
        driver.Queue.Error(1).Should().BeNull();
        driver.Queue.Status(3).Should().BeNull();
        driver.Queue.Status(4).Should().BeNull();
        driver.Queue.Version.Should().Be(queuedVersion + 4);
    }

    [TestMethod]
    public void EachHundredMillisecondWindowAllowsFiveAttemptsIncludingSkipsAndRejections()
    {
        var driver = new QueueDriver { Accept = id => id != 2 };
        driver.Subscribed.Add(1);
        for (ulong id = 1; id <= 7; id++)
            driver.Queue.TryEnqueue(id, subscribe: true);

        driver.Dispatch(0);
        driver.Attempts.Should().Equal(2UL, 3UL, 4UL, 5UL);
        driver.Queue.Count.Should().Be(2);
        driver.Dispatch(99);
        driver.Attempts.Should().Equal(2UL, 3UL, 4UL, 5UL);
        driver.Dispatch(100);

        driver.Attempts.Should().Equal(2UL, 3UL, 4UL, 5UL, 6UL, 7UL);
        driver.Queue.Count.Should().Be(0);
    }

    [TestMethod]
    public void RejectedStartPausesOfflineButFailsOnlineAndStartedOnlyRunsAfterAcceptance()
    {
        var driver = new QueueDriver();
        var queue = driver.Queue;
        var started = 0;
        var versionAtStart = 0L;
        string statusAtStart = null;
        string errorAtStart = null;
        void Started()
        {
            started++;
            versionAtStart = queue.Version;
            statusAtStart = queue.Status(9);
            errorAtStart = queue.Error(9);
        }

        driver.Accept = _ => driver.Online = false;
        queue.TryEnqueue(9, subscribe: true, started: Started);
        var queuedVersion = queue.Version;
        driver.Dispatch(0);

        driver.Attempts.Should().Equal(9UL);
        driver.Pauses.Should().Equal((9UL, "Steam went offline while sending the request"));
        started.Should().Be(0);
        queue.Count.Should().Be(1);
        queue.Error(9).Should().BeNull();
        queue.Version.Should().Be(queuedVersion);

        driver.Online = true;
        driver.Accept = _ => false;
        driver.Dispatch(100);

        started.Should().Be(0);
        queue.Count.Should().Be(0);
        queue.Error(9).Should().Be("Steam could not start the subscription.");
        queue.Version.Should().Be(queuedVersion + 1);

        driver.Accept = _ => true;
        queue.TryEnqueue(9, subscribe: true, started: Started);
        driver.Dispatch(200);

        driver.Attempts.Should().Equal(9UL, 9UL, 9UL);
        started.Should().Be(1);
        statusAtStart.Should().Be("Subscribing…");
        errorAtStart.Should().BeNull();
        versionAtStart.Should().Be(queuedVersion + 3);
        driver.Callbacks[9].Disposals.Should().Be(0);

        queue.Complete(9, "Steam subscription failed: AccessDenied.");

        queue.Error(9).Should().Be("Steam subscription failed: AccessDenied.");
        queue.Status(9).Should().BeNull();
        queue.Version.Should().Be(versionAtStart + 1);
        driver.Callbacks[9].Disposals.Should().Be(1);
        started.Should().Be(1);
    }

    [TestMethod]
    public void OutstandingRequestsLimitDispatchUntilAResultArrives()
    {
        var driver = new QueueDriver();
        for (ulong id = 1; id <= 22; id++)
            driver.Queue.TryEnqueue(id, true);

        for (var now = 0; now <= 400; now += 100)
            driver.Dispatch(now);

        driver.Attempts.Should().HaveCount(20);
        driver.Queue.Count.Should().Be(2);
        driver.Queue.Complete(3, null);
        driver.Dispatch(500);
        driver.Attempts.Should().HaveCount(21).And.EndWith(21UL);
        driver.Queue.Count.Should().Be(1);
    }

    [TestMethod]
    public void TimeoutReconcilesBothActionsWithoutResendingAndReleasesCallbacks()
    {
        var driver = new QueueDriver();
        driver.Subscribed.UnionWith([2, 4]);
        for (ulong id = 1; id <= 6; id++)
            driver.Queue.TryEnqueue(id, id != 2 && id != 4);

        driver.Dispatch(0);
        driver.Dispatch(100);
        driver.Subscribed.Add(1);
        driver.Subscribed.Remove(2);
        driver.Dispatch(29999);
        driver.Callbacks[1].Disposals.Should().Be(0);
        driver.Dispatch(30000);
        driver.Queue.Error(1).Should().BeNull();
        driver.Queue.Error(2).Should().BeNull();
        driver.Queue.Error(3).Should().Contain("timed out");
        driver.Queue.Error(4).Should().Contain("timed out");
        driver.Callbacks[1].Disposals.Should().Be(1);
        driver.Callbacks[4].Disposals.Should().Be(1);
        driver.Callbacks[6].Disposals.Should().Be(0);
        driver.Online = false;
        driver.Dispatch(30100);
        driver.Callbacks[6].Disposals.Should().Be(1);
        driver.Queue.Error(6).Should().Contain("timed out");
        driver.Attempts.Should().Equal(1UL, 2UL, 3UL, 4UL, 5UL, 6UL);
        driver.Queue.TryEnqueue(4, false).Should().BeTrue();
    }

    private sealed class QueueDriver
    {
        internal QueueDriver() => Queue = new(0, static () => new object(), (_, id, _) => Blocked.Contains(id) ? "Installed" : null);

        internal SubscriptionQueue<object> Queue { get; }
        internal bool Online { get; set; } = true;
        internal Func<ulong, bool> Accept { get; set; } = _ => true;
        internal HashSet<ulong> Subscribed { get; } = new();
        internal HashSet<ulong> Blocked { get; } = new();
        internal List<ulong> Attempts { get; } = new();
        internal List<(ulong Id, string Reason)> Pauses { get; } = new();
        internal Dictionary<ulong, Callback> Callbacks { get; } = new();

        internal void Dispatch(long now) => Queue.Dispatch<int>(now, () => Online, Subscribed.Contains,
            Start, Track, (id, reason) => Pauses.Add((id, reason)));

        private int? Start(SubscriptionRequest request)
        {
            Attempts.Add(request.Id);
            return Accept(request.Id) ? 1 : null;
        }

        private void Track(SubscriptionRequest request, int call)
        {
            var callback = new Callback();
            Queue.Track(request.Id, request.Subscribe, callback);
            Callbacks[request.Id] = callback;
        }
    }

    private sealed class Callback : IDisposable
    {
        internal int Disposals { get; private set; }

        public void Dispose() => Disposals++;
    }
}
