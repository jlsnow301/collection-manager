using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionProfileTests
{
    private static readonly WorkshopCollection Original = new(101, "Original", [Mod(1), Mod(2), Mod(3)]);
    private static readonly WorkshopCollection Changed = new(101, "Renamed", [Mod(2), Mod(1), Mod(4)]);
    private DirectoryInfo directory;
    private string path;

    [TestInitialize]
    public void CreateProfileDirectory()
    {
        directory = Directory.CreateTempSubdirectory("collections-tests-");
        path = Path.Combine(directory.FullName, "Collections.json");
    }

    [TestCleanup]
    public void RemoveProfileDirectory() => directory.Delete(recursive: true);

    [TestMethod]
    public void FollowPersistsWithoutAnnouncingAndUnfollowSurvivesRestart()
    {
        var profile = FollowOriginal();
        profile.TakeAnnouncements().Should().Be(0);

        var restarted = new CollectionProfile(path, _ => Task.FromResult(Original));
        restarted.Update();
        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.Unfollow(Original.Id).Should().BeTrue();

        var archived = new CollectionProfile(path, _ => throw new System.InvalidOperationException("Unfollowed collections must not be checked."));
        archived.All.Should().BeEmpty();
        var entry = archived.Entries.Should().ContainSingle().Which;
        entry.Unfollowed.Should().BeTrue();
        entry.Preview.Members.Should().Equal(Original.Members);
        archived.Check(Original.Id);
        archived.Follow(Original.Id);
        archived.Entries.Should().ContainSingle().Which.Unfollowed.Should().BeFalse();
        new CollectionProfile(path, _ => Task.FromResult(Original)).Get(Original.Id).Members.Should().Equal(Original.Members);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InFlightRecheckCannotChangeAnUnfollowedSnapshot(bool restoreBeforeCompletion)
    {
        FollowOriginal();
        var refresh = new TaskCompletionSource<WorkshopCollection>();
        var profile = new CollectionProfile(path, _ => refresh.Task);

        profile.Unfollow(Original.Id).Should().BeTrue();
        if (restoreBeforeCompletion)
            profile.Follow(Original.Id);
        refresh.SetResult(Changed);
        profile.Update();

        profile.TakeAnnouncements().Should().Be(0);
        if (!restoreBeforeCompletion)
        {
            profile.Entries.Should().ContainSingle().Which.Preview.Title.Should().Be(Original.Title);
            profile.Follow(Original.Id);
        }
        profile.Get(Original.Id).Title.Should().Be(Original.Title);
    }

    [TestMethod]
    public void FailedArchiveOrRestoreSaveLeavesTheCollectionInItsPreviousSection()
    {
        var profile = FollowOriginal();
        Directory.CreateDirectory(path + ".tmp");
        profile.Unfollow(Original.Id).Should().BeFalse();
        profile.Entries.Should().ContainSingle().Which.Followed.Should().Be(Original);
        Directory.Delete(path + ".tmp");
        profile.Unfollow(Original.Id).Should().BeTrue();

        Directory.CreateDirectory(path + ".tmp");
        profile.Follow(Original.Id);
        profile.Entries.Should().ContainSingle().Which.Unfollowed.Should().BeTrue();
        profile.All.Should().BeEmpty();
    }

    [TestMethod]
    public void StartupRefreshAnnouncesChangesOnceAndAdvancesSavedBaseline()
    {
        FollowOriginal();
        var refresh = new TaskCompletionSource<WorkshopCollection>();
        var restarted = new CollectionProfile(path, _ => refresh.Task);
        restarted.Update();
        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.TakeAnnouncements().Should().Be(0);

        refresh.SetResult(Changed);
        restarted.Update();

        var change = restarted.Changes[Original.Id];
        change.After.Title.Should().Be("Renamed");
        change.Reordered.Should().BeTrue();
        change.Added.Should().Be(1);
        change.Removed.Should().Be(1);
        change.Mods.Should().Equal(new ModChange(null, Mod(4)), new ModChange(Mod(3), null));
        restarted.Get(Original.Id).Members.Should().Equal(Changed.Members);
        restarted.TakeAnnouncements().Should().Be(1);
        restarted.TakeAnnouncements().Should().Be(0);

        var nextBoot = new CollectionProfile(path, _ => Task.FromResult(Changed));
        nextBoot.Update();
        nextBoot.Get(Original.Id).Title.Should().Be(Changed.Title);
        nextBoot.Changes[Original.Id].After.Members.Should().Equal(Changed.Members);
        nextBoot.TakeAnnouncements().Should().Be(0);
    }

    [TestMethod]
    public void FailedStartupRefreshKeepsSavedBaselineForRetry()
    {
        FollowOriginal();
        var restarted = new CollectionProfile(path, _ => Task.FromException<WorkshopCollection>(new HttpRequestException()));

        restarted.Update();

        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.Error(Original.Id).Should().Be("Could not reach the Steam Workshop.");
        restarted.TakeAnnouncements().Should().Be(0);

        var retryAfterRestart = new CollectionProfile(path, _ => Task.FromResult(Changed));
        retryAfterRestart.Update();
        retryAfterRestart.TakeAnnouncements().Should().Be(1);
    }

    [TestMethod]
    public void IgnoreAndUnignoreSurviveRestartAndCollectionRefresh()
    {
        var profile = FollowOriginal();
        profile.SetIgnored(2, true).Should().BeTrue();
        var version = profile.IgnoreVersion;
        profile.SetIgnored(2, true).Should().BeTrue();
        profile.IgnoreVersion.Should().Be(version);

        var restarted = new CollectionProfile(path, _ => Task.FromResult(Changed));
        restarted.Update();
        restarted.IsIgnored(2).Should().BeTrue();
        restarted.IsIgnored(4).Should().BeFalse();
        restarted.SetIgnored(2, false).Should().BeTrue();
        restarted.IgnoreVersion.Should().Be(1);
        restarted.AllowsSubscription(2).Should().BeTrue();

        new CollectionProfile(path, _ => Task.FromResult(Changed)).IsIgnored(2).Should().BeFalse();
    }

    [TestMethod]
    public void LegacyIgnoredIdsGainProvenanceWithoutLosingUnknownIds()
    {
        FollowOriginal();
        File.WriteAllText(Path.ChangeExtension(path, ".ignored.json"), "[2,9001]");
        var profile = new CollectionProfile(path);

        profile.SetIgnored(2, true, Original).Should().BeTrue();
        profile.SetIgnored(3, true, Original).Should().BeTrue();
        var saved = File.ReadAllText(Path.ChangeExtension(path, ".ignored.json"));
        saved.Should().Contain("\"Id\":101").And.Contain("Original");

        var restarted = new CollectionProfile(path);
        restarted.IgnoredEntries().Should().Equal(
            (9001UL, (string)null, (string)null),
            (2UL, "Mod 2", "Original"),
            (3UL, "Mod 3", "Original"));
        restarted.IgnoredMods.Should().BeEquivalentTo(new ulong[] { 2, 3, 9001 });
    }

    [TestMethod]
    public void FailedIgnoreSaveKeepsPreviousState()
    {
        var profile = FollowOriginal();
        var initialVersion = profile.IgnoreVersion;
        var initialReviewVersion = profile.ReviewVersion;
        Directory.CreateDirectory(Path.ChangeExtension(path, ".ignored.json.tmp"));

        profile.SetIgnored(2, true).Should().BeFalse();
        profile.IsIgnored(2).Should().BeFalse();
        profile.AllowsSubscription(2).Should().BeTrue();
        profile.IgnoreVersion.Should().Be(initialVersion);
        profile.ReviewVersion.Should().Be(initialReviewVersion);
    }

    [TestMethod]
    public void InvalidIgnoreSettingsBlockNewSubscriptionsWithoutDisablingRemovals()
    {
        FollowOriginal();
        File.WriteAllText(Path.ChangeExtension(path, ".ignored.json"), "invalid JSON");
        var profile = new CollectionProfile(path, _ => Task.FromResult(Changed));
        profile.Update();

        profile.IgnoreLoadError.Should().NotBeNull();
        profile.AllowsSubscription(4).Should().BeFalse();
        profile.SetIgnored(4, true).Should().BeFalse();
        profile.ReviewMods().Should().ContainSingle(row => row.Mod.Id == 4).Which.Subscription.Should().BeNull();
        Actions(profile).Should().Equal((3UL, false));
    }

    [TestMethod]
    public void CheckingShowsProgressAndPreviewsWithoutFollowingUntilExplicitlySaved()
    {
        var lookup = new TaskCompletionSource<WorkshopCollection>();
        var profile = new CollectionProfile(path, _ => lookup.Task);

        profile.Check(Original.Id);
        profile.Update();
        profile.Progress(Original.Id).Should().NotBeNull();
        profile.Entries.Should().BeEmpty();

        lookup.SetResult(Original);
        profile.Update();
        var preview = profile.Entries.Should().ContainSingle().Which;
        preview.Followed.Should().BeNull();
        preview.Preview.Members.Should().Equal(Original.Members);
        new CollectionProfile(path).All.Should().BeEmpty();

        profile.Follow(Original.Id);
        profile.Progress(Original.Id).Should().BeNull();
        profile.Entries.Should().ContainSingle().Which.Followed.Should().Be(Original);
        new CollectionProfile(path, _ => lookup.Task).Get(Original.Id).Title.Should().Be(Original.Title);
    }

    [TestMethod]
    public void StartupLookupsAreBoundedAndCompletedChangesDrainAsOneBatch()
    {
        var ids = Enumerable.Range(101, 6).Select(id => (ulong)id).ToArray();
        SaveCollections(ids);
        var completions = ids.Select(_ => new TaskCompletionSource<WorkshopCollection>()).ToArray();
        var started = new ulong[ids.Length];
        var startCount = 0;
        var profile = new CollectionProfile(path, id =>
        {
            started[startCount++] = id;
            return completions[Array.IndexOf(ids, id)].Task;
        });

        started.Take(startCount).Should().Equal(ids.Take(4));
        profile.IsChecking(ids[4]).Should().BeTrue();
        profile.Progress(ids[4]).Should().Contain("Waiting");
        profile.IsChecking(ids[5]).Should().BeTrue();
        profile.Progress(ids[5]).Should().Contain("Waiting");

        for (var index = 0; index < 4; index++)
            completions[index].SetResult(Snapshot(ids[index], $"Updated {ids[index]}"));
        profile.Update();

        started.Take(startCount).Should().Equal(ids);
        profile.Changes.Should().HaveCount(4);
        profile.TakeAnnouncements().Should().Be(0);
        completions[4].SetResult(Snapshot(ids[4], $"Collection {ids[4]}"));
        completions[5].SetResult(Snapshot(ids[5], $"Collection {ids[5]}"));
        profile.Update();
        profile.TakeAnnouncements().Should().Be(4);
        profile.TakeAnnouncements().Should().Be(0);
    }

    [TestMethod]
    public void FailedCompletedBatchKeepsEverySavedSnapshotAndPublishesNothing()
    {
        var ids = Enumerable.Range(201, 4).Select(id => (ulong)id).ToArray();
        SaveCollections(ids);
        var completions = ids.Select(_ => new TaskCompletionSource<WorkshopCollection>()).ToArray();
        var profile = new CollectionProfile(path, id => completions[Array.IndexOf(ids, id)].Task);
        var before = File.ReadAllText(path);
        for (var index = 0; index < ids.Length; index++)
            completions[index].SetResult(Snapshot(ids[index], $"Changed {ids[index]}"));
        Directory.CreateDirectory(path + ".tmp");

        profile.Update();

        File.ReadAllText(path).Should().Be(before);
        profile.Changes.Should().BeEmpty();
        profile.TakeAnnouncements().Should().Be(0);
        foreach (var id in ids)
        {
            profile.Get(id).Title.Should().Be($"Collection {id}");
            profile.Error(id).Should().Be("Could not save the collection snapshot.");
        }
        Directory.Delete(path + ".tmp");
    }

    [TestMethod]
    public void PreviewCountCapEvictsOldestUnpinnedAndKeepsSelectedAndNewest()
    {
        var ids = Enumerable.Range(1001, 105).Select(id => (ulong)id).ToArray();
        var profile = new CollectionProfile(path, id => Task.FromResult(Snapshot(id, $"Preview {id}", 1)));
        profile.SetSelectedPreview(ids[0]);
        foreach (var id in ids)
            profile.Check(id);
        while (ids.Any(profile.IsChecking))
            profile.Update();

        profile.Preview(ids[0]).Should().NotBeNull();
        profile.Preview(ids[1]).Should().BeNull();
        profile.Preview(ids[^1]).Should().NotBeNull();
        profile.Entries.Should().HaveCount(100);
    }

    [TestMethod]
    public void PreviewMemberBudgetEvictsOldestUnpinnedEntries()
    {
        var ids = Enumerable.Range(3001, 40).Select(id => (ulong)id).ToArray();
        var profile = new CollectionProfile(path, id => Task.FromResult(Snapshot(id, $"Preview {id}", 600)));
        profile.SetSelectedPreview(ids[0]);
        foreach (var id in ids)
            profile.Check(id);
        while (ids.Any(profile.IsChecking))
            profile.Update();

        profile.Preview(ids[0]).Should().NotBeNull();
        profile.Preview(ids[1]).Should().BeNull();
        profile.Preview(ids[^1]).Should().NotBeNull();
        profile.Entries.Count.Should().BeLessThan(ids.Length);
        profile.Entries.Sum(entry => entry.Preview?.Members.Length ?? 0).Should().BeLessThanOrEqualTo(21200);
    }

    [TestMethod]
    public void SelectedPreviewAndOversizedNewestPreviewSurviveMemberBudgetEviction()
    {
        var ids = new ulong[] { 4001, 4002, 4003 };
        var profile = new CollectionProfile(path, id => Task.FromResult(Snapshot(id, $"Preview {id}", id == 4003 ? 21001 : 600)));
        profile.SetSelectedPreview(ids[0]);
        foreach (var id in ids)
            profile.Check(id);
        profile.Update();

        profile.Preview(ids[0]).Should().NotBeNull();
        profile.Preview(ids[1]).Should().BeNull();
        profile.Preview(ids[2]).Members.Should().HaveCount(21001);
    }

    [TestMethod]
    public void ModalLookupSurvivesAnotherOversizedPreviewCompletingBeforeSelection()
    {
        const ulong requestedId = 4101;
        const ulong otherId = 4102;
        var profile = new CollectionProfile(path, id => Task.FromResult(Snapshot(id, $"Preview {id}", 20001)));
        profile.SetLookupPreview(requestedId);
        profile.Check(requestedId);
        profile.Check(otherId);

        profile.Update();

        profile.Preview(requestedId).Should().NotBeNull();
        profile.Preview(otherId).Should().NotBeNull();
    }

    [TestMethod]
    public void FailedCheckDoesNotAddAnEntryAndCanBeRetried()
    {
        var reply = Task.FromException<WorkshopCollection>(new InvalidDataException("Not a Workshop collection."));
        var profile = new CollectionProfile(path, _ => reply);
        profile.Check(Original.Id);
        profile.Update();
        profile.Entries.Should().BeEmpty();
        profile.Error(Original.Id).Should().Be("Not a Workshop collection.");

        reply = Task.FromResult(Original);
        profile.Check(Original.Id);
        profile.Update();
        profile.Entries.Should().ContainSingle().Which.Id.Should().Be(Original.Id);
        profile.All.Should().BeEmpty();
    }


    [TestMethod]
    public void FollowingParentsSuggestsAvailableNestedCollectionsOnceUntilTheyAreFollowed()
    {
        var child = new WorkshopCollection(202, "Child", [Mod(2)]);
        var nested = new WorkshopMember(child.Id, child.Title, true, true);
        var parent = Original with { Members = [nested, Mod(1), new(303, "Unavailable", true, false)] };
        var otherParent = new WorkshopCollection(404, "Other parent", [nested]);
        var profile = new CollectionProfile(path, id => Task.FromResult(id == parent.Id ? parent : id == otherParent.Id ? otherParent : child));

        profile.Check(parent.Id);
        profile.Update();
        profile.Entries.Should().ContainSingle();
        profile.Follow(parent.Id);
        profile.Check(otherParent.Id);
        profile.Update();
        profile.Follow(otherParent.Id);
        profile.Entries.Should().HaveCount(3).And.ContainSingle(entry => entry.SuggestedBy == parent && entry.Id == child.Id);

        profile.Check(child.Id);
        profile.Update();
        var preview = profile.Entries.Should().HaveCount(3).And.ContainSingle(entry => entry.Id == child.Id).Which;
        preview.Preview.Members.Should().Equal(child.Members);
        preview.Followed.Should().BeNull();
        preview.SuggestedBy.Should().Be(parent);
        profile.Unfollow(parent.Id).Should().BeTrue();
        profile.Entries.Should().ContainSingle(entry => entry.Id == child.Id && entry.SuggestedBy == otherParent);
        profile.Unfollow(otherParent.Id).Should().BeTrue();
        profile.Entries.Should().ContainSingle(entry => entry.Id == child.Id && entry.SuggestedBy == null);
        profile.Follow(otherParent.Id);
        profile.Update();

        profile.Follow(child.Id);
        profile.Entries.Should().ContainSingle(entry => entry.Id == child.Id && entry.Followed == child && entry.SuggestedBy == null);
        profile.Unfollow(child.Id).Should().BeTrue();
        var archivedChild = profile.Entries.Should().ContainSingle(entry => entry.Id == child.Id).Which;
        archivedChild.Unfollowed.Should().BeTrue();
        archivedChild.SuggestedBy.Should().BeNull();
        profile.Entries[0].Followed.Should().Be(otherParent);
    }

    [TestMethod]
    public void ReviewActionsRespectScopeAndKeepSharedModsWithoutDuplicateRequests()
    {
        var second = new WorkshopCollection(202, "Second", [Mod(3), Mod(6), Mod(7)]);
        var currentFirst = Original with { Members = [Mod(1), Mod(4), Mod(5), new(9, "Private mod", false, false)] };
        var currentSecond = second with { Members = [Mod(3), Mod(4), Mod(8), new(303, "Nested", true, true)] };
        var profile = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? Original : second));
        profile.Follow(Original.Id);
        profile.Follow(second.Id);
        profile.Update();
        profile.SetIgnored(5, true).Should().BeTrue();

        var restarted = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? currentFirst : currentSecond));
        restarted.Update();
        restarted.Changes[second.Id].Added.Should().Be(2);
        restarted.Changes[second.Id].NestedChanged.Should().BeTrue();
        Actions(restarted, Original.Id).Should().BeEquivalentTo(new[] { (4UL, true), (2UL, false) });
        Actions(restarted, second.Id).Should().BeEquivalentTo(new[] { (4UL, true), (8UL, true), (6UL, false), (7UL, false) });
        Actions(restarted).Should().BeEquivalentTo(new[] { (4UL, true), (8UL, true), (2UL, false), (6UL, false), (7UL, false) });
        restarted.ReviewMods().Should().ContainSingle(row => row.Mod.Id == 4).Which.Summary.Should().Be("+ Added");
        restarted.ReviewMods(Original.Id).Single(row => row.Mod.Id == 3).Protection.Should().Be("Second");
    }

    [TestMethod]
    public void RecheckKeepsUnreviewedChangesAndCollapsesRevertedMembership()
    {
        FollowOriginal();
        var snapshot = Changed;
        var profile = new CollectionProfile(path, _ => Task.FromResult(snapshot));
        profile.Update();
        profile.TakeAnnouncements().Should().Be(1);

        var renamedMod = Mod(1) with { Title = "New name", Available = false };
        snapshot = Original with { Members = [renamedMod, Mod(2), Mod(3), Mod(5)] };
        profile.Recheck(Original.Id);
        profile.Update();

        var change = profile.Changes[Original.Id];
        change.Mods.Should().Equal(new ModChange(Mod(1), renamedMod), new ModChange(null, Mod(5)));
        change.Added.Should().Be(1);
        change.Removed.Should().Be(0);
        Actions(profile).Should().Equal((5UL, true));
    }

    [TestMethod]
    public void IgnoringOneChangeCanBeUndoneAndDoesNotHideLaterChanges()
    {
        FollowOriginal();
        var snapshot = Changed;
        var profile = new CollectionProfile(path, _ => Task.FromResult(snapshot));
        profile.Update();

        var removed = profile.ReviewMods().Single(row => row.Mod.Id == 3);
        profile.SetChangeIgnored(removed, true);
        Actions(profile).Should().Equal((4UL, true));
        profile.ReviewMods(dismissed: true).Should().ContainSingle().Which.Mod.Id.Should().Be(3);
        var reopened = new CollectionProfile(path);
        reopened.ReviewMods().Should().Contain(row => row.Mod.Id == 3);
        reopened.ReviewMods(dismissed: true).Should().BeEmpty();

        profile.SetChangeIgnored(removed, false);
        Actions(profile).Should().Contain((3UL, false));
        profile.SetChangeIgnored(removed, true);
        snapshot = Original;
        profile.Recheck(Original.Id);
        profile.Update();
        snapshot = Changed;
        profile.Recheck(Original.Id);
        profile.Update();

        Actions(profile).Should().Contain((3UL, false));
        profile.ReviewMods(dismissed: true).Should().BeEmpty();
    }

    [TestMethod]
    public void RemovingAWorkshopItemFromOneCollectionAndAddingItToAnotherNeverOffersUnsubscribe()
    {
        var moved = Mod(1);
        var second = new WorkshopCollection(202, "Second", [Mod(7)]);
        var firstSnapshot = Original;
        var secondSnapshot = second;
        var profile = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? firstSnapshot : secondSnapshot));
        profile.Follow(Original.Id);
        profile.Follow(second.Id);
        profile.Update();
        firstSnapshot = Original with { Members = [Mod(2), Mod(3)] };
        secondSnapshot = second with { Members = [Mod(7), moved] };
        profile.Recheck(Original.Id);
        profile.Recheck(second.Id);
        profile.Update();

        var row = profile.ReviewMods().Should().ContainSingle().Which;
        row.Subscription.Should().BeTrue();
        row.Summary.Should().Be("+ Added · − Removed");
        profile.ReviewMods(Original.Id).Should().ContainSingle().Which.Protection.Should().Be("Second");

        profile.SetIgnored(moved.Id, true).Should().BeTrue();
        Actions(profile).Should().BeEmpty();
        profile.SetIgnored(moved.Id, false).Should().BeTrue();
        Actions(profile).Should().Equal((moved.Id, true));
    }

    [TestMethod]
    public void RestartRestoresUnreviewedDiffWithoutAnnouncingAndRevertsToBaseline()
    {
        FollowOriginal();
        var changed = new CollectionProfile(path, _ => Task.FromResult(Changed));
        changed.Update();
        changed.TakeAnnouncements().Should().Be(1);

        var failedRefresh = new CollectionProfile(path, _ => Task.FromException<WorkshopCollection>(new HttpRequestException()));
        failedRefresh.Changes[Original.Id].After.Members.Should().Equal(Changed.Members);
        failedRefresh.Update();
        failedRefresh.Changes.Should().ContainKey(Original.Id);
        failedRefresh.TakeAnnouncements().Should().Be(0);

        var equalRefresh = new CollectionProfile(path, _ => Task.FromResult(Changed));
        equalRefresh.Update();
        equalRefresh.Changes.Should().ContainKey(Original.Id);
        equalRefresh.TakeAnnouncements().Should().Be(0);

        var reverted = new CollectionProfile(path, _ => Task.FromResult(Original));
        reverted.Update();
        reverted.Changes.Should().BeEmpty();
        reverted.Get(Original.Id).Members.Should().Equal(Original.Members);
        reverted.TakeAnnouncements().Should().Be(0);
    }

    [TestMethod]
    public void SingleAcknowledgmentPersistsTitleOrderAndNestedOnlyChanges()
    {
        FollowOriginal();
        var nested = new WorkshopMember(202, "Nested", true, true);
        var latest = Original with { Title = "Renamed collection", Members = [Mod(2), Mod(1), Mod(3), nested] };
        var profile = new CollectionProfile(path, _ => Task.FromResult(latest));
        profile.Update();

        var change = profile.Change(Original.Id);
        change.Before.Title.Should().Be(Original.Title);
        change.Reordered.Should().BeTrue();
        change.NestedChanged.Should().BeTrue();
        change.Mods.Should().BeEmpty();
        profile.MarkReviewed([change.After], all: false, out var stale).Should().BeTrue();
        stale.Should().BeFalse();
        profile.Changes.Should().BeEmpty();

        var restarted = new CollectionProfile(path, _ => Task.FromResult(latest));
        restarted.Changes.Should().BeEmpty();
        restarted.Update();
        restarted.TakeAnnouncements().Should().Be(0);
    }

    [TestMethod]
    public void StaleSingleAndAllAcknowledgmentsRejectChangedSnapshotsAndNewQueueEntries()
    {
        var second = new WorkshopCollection(202, "Second", [Mod(6)]);
        var firstLatest = Changed;
        var secondLatest = second;
        var initial = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? Original : second));
        initial.Follow(Original.Id);
        initial.Follow(second.Id);
        initial.Update();

        var profile = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? firstLatest : secondLatest));
        profile.Update();
        var staleSingle = profile.Change(Original.Id).After;
        firstLatest = Changed with { Title = "Newest first" };
        profile.Recheck(Original.Id);
        profile.Update();
        profile.MarkReviewed([staleSingle], all: false, out var stale).Should().BeFalse();
        stale.Should().BeTrue();
        profile.Changes.Should().ContainKey(Original.Id);

        var currentFirst = profile.Change(Original.Id).After;
        secondLatest = second with { Title = "Renamed second" };
        profile.Recheck(second.Id);
        profile.Update();
        profile.MarkReviewed([currentFirst], all: true, out stale).Should().BeFalse();
        stale.Should().BeTrue();
        profile.Changes.Should().HaveCount(2);

        var current = profile.Changes.Values.Select(change => change.After).ToArray();
        profile.MarkReviewed(current, all: true, out stale).Should().BeTrue();
        stale.Should().BeFalse();
        profile.Changes.Should().BeEmpty();
        var restarted = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? firstLatest : secondLatest));
        restarted.Changes.Should().BeEmpty();
        restarted.Update();
        restarted.TakeAnnouncements().Should().Be(0);
    }

    [TestMethod]
    public void FailedAcknowledgmentSaveLeavesDiskAndQueueUnchangedAndCanRetry()
    {
        FollowOriginal();
        var profile = new CollectionProfile(path, _ => Task.FromResult(Changed));
        profile.Update();
        var before = File.ReadAllText(path);
        var snapshot = profile.Change(Original.Id).After;
        Directory.CreateDirectory(path + ".tmp");

        profile.MarkReviewed([snapshot], all: false, out var stale).Should().BeFalse();
        stale.Should().BeFalse();
        File.ReadAllText(path).Should().Be(before);
        profile.Change(Original.Id).After.Should().BeSameAs(snapshot);
        Directory.Delete(path + ".tmp");

        profile.MarkReviewed([snapshot], all: false, out stale).Should().BeTrue();
        profile.Changes.Should().BeEmpty();
    }

    [TestMethod]
    public void MalformedReviewedSnapshotFailsClosedWithoutRewritingProfile()
    {
        const string saved = "[{\"Id\":101,\"Title\":\"Current\",\"Members\":[{\"Id\":1,\"Title\":\"Mod 1\",\"IsCollection\":false,\"Available\":true}],\"Reviewed\":{\"Title\":null,\"Members\":[]}}]";
        File.WriteAllText(path, saved);

        var profile = new CollectionProfile(path);

        profile.LoadError.Should().NotBeNull();
        profile.All.Should().BeEmpty();
        File.ReadAllText(path).Should().Be(saved);
    }

    [TestMethod]
    public void OrphanedAlwaysIgnoredIdsSurviveRestartAndCanBeRemoved()
    {
        var profile = new CollectionProfile(path);
        profile.SetIgnored(9001, true).Should().BeTrue();
        var restarted = new CollectionProfile(path);

        restarted.IgnoredMods.Should().Contain(9001);
        restarted.FindReviewMod(9001).Should().BeNull();
        restarted.SetIgnored(9001, false).Should().BeTrue();
        new CollectionProfile(path).IgnoredMods.Should().NotContain(9001);
    }

    private void SaveCollections(params ulong[] ids) => File.WriteAllText(path, JsonSerializer.Serialize(
        ids.Select(id => new { Id = id, Title = $"Collection {id}", Members = Array.Empty<WorkshopMember>() })));

    private static WorkshopCollection Snapshot(ulong id, string title, int memberCount = 0) => new(id, title,
        Enumerable.Range(0, memberCount).Select(index => Mod(id * 100000 + (ulong)index + 1)).ToArray());

    private static (ulong Id, bool Subscribe)[] Actions(CollectionProfile profile, ulong collectionId = 0) =>
        profile.ReviewMods(collectionId).Where(row => row.Subscription.HasValue)
            .Select(row => (row.Mod.Id, row.Subscription.Value)).ToArray();

    private CollectionProfile FollowOriginal()
    {
        var profile = new CollectionProfile(path, _ => Task.FromResult(Original));
        profile.Check(Original.Id);
        profile.Update();
        profile.Follow(Original.Id);
        return profile;
    }

    private static WorkshopMember Mod(ulong id) => new(id, $"Mod {id}", false, true);
}
