using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Xml.Linq;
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
        path = Path.Combine(directory.FullName, "Collections.xml");
    }

    [TestCleanup]
    public void RemoveProfileDirectory() => directory.Delete(recursive: true);

    [TestMethod]
    public void FollowPersistsWithoutCreatingChangesAndUnfollowSurvivesRestart()
    {
        var profile = FollowOriginal();
        profile.Changes.Should().BeEmpty();

        var restarted = new CollectionProfile(path, _ => Task.FromResult(Original));
        restarted.Update();
        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.Unfollow(Original.Id).Should().BeTrue();

        var archiveLookups = new List<ulong>();
        var archived = new CollectionProfile(path, id =>
        {
            archiveLookups.Add(id);
            return Task.FromResult(Original);
        });
        archived.All.Should().BeEmpty();
        var entry = archived.Entries.Should().ContainSingle().Which;
        entry.Unfollowed.Should().BeTrue();
        entry.Preview.Members.Should().Equal(Original.Members);
        archived.Check(Original.Id);
        archived.Follow(Original.Id);
        archiveLookups.Should().BeEmpty();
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

        profile.Changes.Should().BeEmpty();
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
    public void StartupRefreshPublishesChangesAndAdvancesSavedSnapshot()
    {
        FollowOriginal();
        var refresh = new TaskCompletionSource<WorkshopCollection>();
        var restarted = new CollectionProfile(path, _ => refresh.Task);
        restarted.Update();
        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.Changes.Should().BeEmpty();

        refresh.SetResult(Changed);
        restarted.Update();

        var change = restarted.Changes[Original.Id];
        change.After.Title.Should().Be("Renamed");
        change.Reordered.Should().BeTrue();
        change.Added.Should().Be(1);
        change.Removed.Should().Be(1);
        change.Mods.Should().Equal(new ModChange(null, Mod(4)), new ModChange(Mod(3), null));
        restarted.Get(Original.Id).Members.Should().Equal(Changed.Members);

        var nextBoot = new CollectionProfile(path, _ => Task.FromResult(Changed));
        nextBoot.Update();
        nextBoot.Get(Original.Id).Title.Should().Be(Changed.Title);
        nextBoot.Changes[Original.Id].After.Members.Should().Equal(Changed.Members);
    }

    [TestMethod]
    public void FailedStartupRefreshKeepsSavedBaselineForRetry()
    {
        FollowOriginal();
        var restarted = new CollectionProfile(path, _ => Task.FromException<WorkshopCollection>(new HttpRequestException()));

        restarted.Update();

        restarted.Get(Original.Id).Members.Should().Equal(Original.Members);
        restarted.Error(Original.Id).Should().Be("Could not reach the Steam Workshop.");
        restarted.Changes.Should().BeEmpty();

        var retryAfterRestart = new CollectionProfile(path, _ => Task.FromResult(Changed));
        retryAfterRestart.Update();
        retryAfterRestart.Changes.Should().ContainKey(Original.Id);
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
    [DataRow(".ignored.json", "[2,9001]")]
    [DataRow(".ignored.xml", "<IgnoredMods><Mod id=\"2\"><Source id=\"101\"><Title>Original</Title></Source></Mod><Mod id=\"9001\" /></IgnoredMods>")]
    public void LegacyIgnoredIdsSurviveWithOrWithoutSourceMetadata(string extension, string saved)
    {
        FollowOriginal();
        File.WriteAllText(Path.ChangeExtension(path, extension), saved);
        var profile = new CollectionProfile(path, _ => Task.FromResult(Original));

        profile.SetIgnored(3, true).Should().BeTrue();

        var entries = XElement.Load(Path.ChangeExtension(path, ".ignored.xml")).Elements("Mod").ToArray();
        entries.Select(entry => (ulong)entry.Attribute("id")).Should().BeEquivalentTo(new ulong[] { 2, 3, 9001 });
        entries.Should().OnlyContain(entry => !entry.HasElements);
        var restarted = new CollectionProfile(path, _ => Task.FromResult(Original));
        restarted.IgnoredEntries().Should().Equal((9001UL, (string)null), (2UL, "Mod 2"), (3UL, "Mod 3"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FailedIgnoreSaveKeepsPreviousState(bool wasIgnored)
    {
        var profile = FollowOriginal();
        if (wasIgnored)
            profile.SetIgnored(2, true).Should().BeTrue();
        var initialVersion = profile.IgnoreVersion;
        var initialReviewVersion = profile.ReviewVersion;
        Directory.CreateDirectory(Path.ChangeExtension(path, ".ignored.xml.tmp"));

        profile.SetIgnored(2, !wasIgnored).Should().BeFalse();
        profile.IsIgnored(2).Should().Be(wasIgnored);
        profile.AllowsSubscription(2).Should().Be(!wasIgnored);
        profile.IgnoreVersion.Should().Be(initialVersion);
        profile.ReviewVersion.Should().Be(initialReviewVersion);
    }

    [TestMethod]
    public void InvalidIgnoreSettingsBlockWorkshopActionsFromReview()
    {
        FollowOriginal();
        File.WriteAllText(Path.ChangeExtension(path, ".ignored.xml"), "invalid XML");
        var profile = new CollectionProfile(path, _ => Task.FromResult(Changed));
        profile.Update();

        profile.IgnoreLoadError.Should().NotBeNull();
        profile.AllowsSubscription(4).Should().BeFalse();
        profile.SetIgnored(4, true).Should().BeFalse();
        profile.ReviewMods().Should().ContainSingle(row => row.Mod.Id == 4).Which.Subscription.Should().BeNull();
        Actions(profile).Should().BeEmpty();
        profile.ConfirmedReviewRemovals(0, profile.ReviewDeltas().ToHashSet()).Should().BeEmpty();
        profile.CanDispatchReviewRemoval(3).Should().BeFalse();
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
        new CollectionProfile(path, _ => lookup.Task).All.Should().BeEmpty();

        profile.Follow(Original.Id);
        profile.Progress(Original.Id).Should().BeNull();
        profile.Entries.Should().ContainSingle().Which.Followed.Should().Be(Original);
        new CollectionProfile(path, _ => lookup.Task).Get(Original.Id).Title.Should().Be(Original.Title);
    }

    [TestMethod]
    public void StartupLookupsAreBoundedAndDrainTheQueue()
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
        profile.Changes.Should().BeEmpty();
        completions[4].SetResult(Snapshot(ids[4], $"Collection {ids[4]}"));
        completions[5].SetResult(Snapshot(ids[5], $"Collection {ids[5]}"));
        profile.Update();
        profile.Changes.Keys.Should().BeEquivalentTo(ids.Take(4));
    }

    [TestMethod]
    public void StartupCoalescesAcrossFramesWithoutWaitingForASlowCollection()
    {
        SaveCollections(101, 102, 103);
        var saved = File.ReadAllBytes(path);
        var slow = new TaskCompletionSource<WorkshopCollection>();
        var second = new TaskCompletionSource<WorkshopCollection>();
        var profile = new CollectionProfile(path, id => id == 103 ? slow.Task :
            id == 102 ? second.Task : Task.FromResult(Snapshot(id, "First")));
        profile.Update(0);
        second.SetResult(Snapshot(102, "Second"));
        profile.Update(249);
        File.ReadAllBytes(path).Should().Equal(saved);
        profile.Changes.Should().BeEmpty();
        profile.Update(250);
        profile.Changes.Keys.Should().BeEquivalentTo(new ulong[] { 101, 102 });
        var restarted = new CollectionProfile(path, _ => slow.Task);
        restarted.Get(101).Title.Should().Be("First");
        restarted.Get(102).Title.Should().Be("Second");
        restarted.Get(103).Title.Should().Be("Collection 103");
    }

    [TestMethod]
    public void UnfollowDiscardsACompletedButUnpublishedStartupRefresh()
    {
        SaveCollections(101, 102);
        var slow = new TaskCompletionSource<WorkshopCollection>();
        var profile = new CollectionProfile(path, id => id == 102 ? slow.Task : Task.FromResult(Snapshot(id, "Changed")));
        profile.Update(0);
        profile.Unfollow(101).Should().BeTrue();
        profile.Follow(101);
        profile.Update(250);
        profile.Get(101).Title.Should().Be("Collection 101");
        profile.IsChecking(101).Should().BeFalse();
    }

    [TestMethod]
    public void RecheckAfterUnfollowingQueuedCollectionWaitsBehindOlderRequests()
    {
        var ids = Enumerable.Range(101, 6).Select(id => (ulong)id).ToArray();
        var fifth = ids[4];
        SaveCollections(ids);
        var pending = ids.ToDictionary(id => id, _ => new TaskCompletionSource<WorkshopCollection>());
        var started = new List<ulong>();
        var profile = new CollectionProfile(path, id =>
        {
            started.Add(id);
            return pending[id].Task;
        });

        profile.Progress(fifth).Should().Contain("Waiting");
        Directory.CreateDirectory(path + ".tmp");
        profile.Unfollow(fifth).Should().BeFalse();
        profile.Progress(fifth).Should().Contain("Waiting");
        Directory.Delete(path + ".tmp");

        profile.Unfollow(fifth).Should().BeTrue();
        profile.IsChecking(fifth).Should().BeFalse();
        profile.Follow(fifth);
        profile.Recheck(fifth);

        pending[ids[0]].SetResult(Snapshot(ids[0], $"Collection {ids[0]}"));
        profile.Update();
        started.Should().Equal(ids.Take(4).Append(ids[5]));
        profile.Progress(fifth).Should().Contain("Waiting");

        pending[ids[5]].SetResult(Snapshot(ids[5], $"Collection {ids[5]}"));
        profile.Update();
        started.Should().Equal(ids.Take(4).Append(ids[5]).Append(fifth));

        pending[fifth].SetResult(Snapshot(fifth, "Fresh recheck"));
        profile.Update();
        profile.Get(fifth).Title.Should().Be("Fresh recheck");
        profile.IsChecking(fifth).Should().BeFalse();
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
        foreach (var id in ids)
        {
            profile.Get(id).Title.Should().Be($"Collection {id}");
            profile.Error(id).Should().Be("Could not save the collection snapshot.");
        }
        Directory.Delete(path + ".tmp");
    }

    [TestMethod]
    public void FailedBatchDoesNotPersistReplacementOrNewFollowButStillPublishesPreview()
    {
        SaveCollections(101);
        var profile = new CollectionProfile(path, id => Task.FromResult(Snapshot(id, $"Reply {id}")));
        profile.Follow(102);
        profile.Check(103);
        Directory.CreateDirectory(path + ".tmp");

        profile.Update();

        profile.Get(101).Title.Should().Be("Collection 101");
        profile.Get(102).Should().BeNull();
        profile.Error(101).Should().Be("Could not save the collection snapshot.");
        profile.Error(102).Should().Be("Could not save the collection snapshot.");
        profile.Entries.Should().ContainSingle(entry => entry.Id == 103).Which.Preview.Title.Should().Be("Reply 103");
        profile.Changes.Should().BeEmpty();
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

        profile.Entries.Should().Contain(entry => entry.Id == ids[0] && entry.Preview != null);
        profile.Entries.Should().NotContain(entry => entry.Id == ids[1]);
        profile.Entries.Should().Contain(entry => entry.Id == ids[ids.Length - 1] && entry.Preview != null);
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

        profile.Entries.Should().Contain(entry => entry.Id == ids[0] && entry.Preview != null);
        profile.Entries.Should().NotContain(entry => entry.Id == ids[1]);
        profile.Entries.Should().Contain(entry => entry.Id == ids[ids.Length - 1] && entry.Preview != null);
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

        profile.Entries.Should().Contain(entry => entry.Id == ids[0] && entry.Preview != null);
        profile.Entries.Should().NotContain(entry => entry.Id == ids[1]);
        profile.Entries.Should().ContainSingle(entry => entry.Id == ids[2]).Which.Preview.Members.Should().HaveCount(21001);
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

        profile.Entries.Should().Contain(entry => entry.Id == requestedId && entry.Preview != null);
        profile.Entries.Should().Contain(entry => entry.Id == otherId && entry.Preview != null);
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
        restarted.Changes[Original.Id].Added.Should().Be(2);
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
        var unavailable = Mod(2) with { Available = false };
        var snapshot = Original with { Members = [Mod(1), unavailable, Mod(3)] };
        var initial = new CollectionProfile(path, _ => Task.FromResult(snapshot));
        initial.Follow(Original.Id);
        initial.Update();
        snapshot = Changed;
        var profile = new CollectionProfile(path, _ => Task.FromResult(snapshot));
        profile.Update();

        var renamedAndUnavailable = Mod(1) with { Title = "New name", Available = false };
        var renamed = Mod(3) with { Title = "Another name" };
        snapshot = Original with { Members = [renamedAndUnavailable, Mod(2), renamed, Mod(5)] };
        profile.Recheck(Original.Id);
        profile.Update();

        var change = profile.Changes[Original.Id];
        change.Mods.Should().Equal(new ModChange(Mod(1), renamedAndUnavailable), new ModChange(unavailable, Mod(2)),
            new ModChange(Mod(3), renamed), new ModChange(null, Mod(5)));
        change.Added.Should().Be(1);
        change.Removed.Should().Be(0);
        Actions(profile).Should().Equal((5UL, true));
        profile.ReviewMods().Select(row => (row.Mod.Id, row.Summary)).Should().Equal(
            (1UL, "Renamed · Now unavailable"), (2UL, "Available again"), (3UL, "Renamed"), (5UL, "+ Added"));
    }

    [TestMethod]
    public void IgnoredAdditionsAreSilentAcrossCollectionsButTheirLaterRemovalsSurviveRestart()
    {
        var ignored = Mod(4);
        var second = new WorkshopCollection(202, "Second", [Mod(7)]);
        var firstNow = Original;
        var secondNow = second;
        Task<WorkshopCollection> Fetch(ulong id) => Task.FromResult(id == Original.Id ? firstNow : secondNow);
        var profile = new CollectionProfile(path, Fetch);
        profile.Follow(Original.Id);
        profile.Follow(second.Id);
        profile.Update();
        profile.SetIgnored(ignored.Id, true).Should().BeTrue();

        firstNow = Original with { Members = [.. Original.Members, ignored] };
        secondNow = second with { Members = [Mod(7), ignored] };
        profile.Recheck(Original.Id);
        profile.Recheck(second.Id);
        profile.Update();
        profile.Changes.Should().BeEmpty();
        profile.ReviewMods().Should().BeEmpty();

        var restarted = new CollectionProfile(path, Fetch);
        restarted.Update();
        restarted.Changes.Should().BeEmpty();
        firstNow = Original;
        restarted.Recheck(Original.Id);
        restarted.Update();
        restarted.Changes.Keys.Should().Equal(Original.Id);
        restarted.ReviewMods(second.Id).Should().BeEmpty();
        var removal = restarted.ReviewMods().Should().ContainSingle().Which;
        removal.Summary.Should().Be("− Removed");
        removal.Subscription.Should().BeNull();

        var reloaded = new CollectionProfile(path, Fetch);
        reloaded.ReviewMods().Should().ContainSingle().Which.Deltas.Should().Equal(removal.Deltas);
        reloaded.MarkReviewed([reloaded.Get(Original.Id)], all: true, out _).Should().BeTrue();
        reloaded.Changes.Should().BeEmpty();
        reloaded.IsIgnored(ignored.Id).Should().BeTrue();
    }

    [TestMethod]
    public void ReturningIgnoredAdditionClearsOnlyItsRemovalWithoutChangingReviewedOrder()
    {
        FollowOriginal();
        var latest = Original with { Members = [Mod(4), Mod(1), Mod(5), Mod(2), Mod(3)] };
        Task<WorkshopCollection> Fetch(ulong _) => Task.FromResult(latest);
        var profile = new CollectionProfile(path, Fetch);
        profile.SetIgnored(4, true).Should().BeTrue();
        profile.SetIgnored(5, true).Should().BeTrue();
        profile.Update();
        profile.Changes.Should().BeEmpty();

        latest = Original;
        profile.Recheck(Original.Id);
        profile.Update();
        profile.Change(Original.Id).Before.Members.Should().Equal(Original.Members);
        profile.Change(Original.Id).Removed.Should().Be(2);

        latest = Original with { Members = [Mod(1), Mod(5), Mod(2), Mod(3)] };
        var restarted = new CollectionProfile(path, Fetch);
        restarted.Change(Original.Id).Before.Members.Should().Equal(Original.Members);
        restarted.Change(Original.Id).Mods.Should().Equal(new ModChange(Mod(4), null), new ModChange(Mod(5), null));
        restarted.Update();
        var remaining = restarted.Change(Original.Id);
        remaining.Reordered.Should().BeFalse();
        remaining.Mods.Should().Equal(new ModChange(Mod(4), null));
        remaining.Removed.Should().Be(1);
        restarted.SetIgnored(4, false).Should().BeTrue();
        Actions(restarted).Should().Equal((4UL, false));

        latest = Original with { Members = [Mod(1), Mod(5), Mod(4), Mod(2), Mod(3)] };
        var returning = new CollectionProfile(path, Fetch);
        var confirmed = returning.ReviewDeltas().ToHashSet();
        returning.ConfirmedReviewRemovals(0, confirmed).Should().Equal(4UL);
        returning.Update();
        returning.ConfirmedReviewRemovals(0, confirmed).Should().BeEmpty();
        returning.Change(Original.Id).Reordered.Should().BeFalse();
        returning.Change(Original.Id).Mods.Should().Equal(new ModChange(null, Mod(4)));
        returning.SetIgnored(4, true).Should().BeTrue();
        returning.Changes.Should().BeEmpty();
        new CollectionProfile(path, Fetch).Changes.Should().BeEmpty();
    }

    [TestMethod]
    public void PendingRemovalsSurviveFailedSavesAndClearOnlyForAcknowledgedOrUnfollowedCollections()
    {
        var second = Original with { Id = 202, Title = "Second" };
        var members = Original.Members;
        Task<WorkshopCollection> Fetch(ulong id) => Task.FromResult((id == Original.Id ? Original : second) with { Members = members });
        var profile = new CollectionProfile(path, Fetch);
        profile.Follow(Original.Id);
        profile.Follow(second.Id);
        profile.Update();
        profile.SetIgnored(4, true).Should().BeTrue();
        members = [Mod(4), .. Original.Members];
        Refresh();
        members = Original.Members;
        Directory.CreateDirectory(path + ".tmp");
        Refresh();
        profile.Changes.Should().BeEmpty();
        profile.Get(Original.Id).Members.First().Id.Should().Be(4);
        Directory.Delete(path + ".tmp");
        Refresh();
        var saved = File.ReadAllText(path);
        var entries = profile.Entries;
        var version = profile.ReviewVersion;
        Directory.CreateDirectory(path + ".tmp");
        profile.MarkReviewed([profile.Get(Original.Id)], all: false, out _).Should().BeFalse();
        profile.Unfollow(second.Id).Should().BeFalse();
        profile.ReviewVersion.Should().Be(version);
        profile.ReviewMods().Single().Deltas.Should().HaveCount(2);
        File.ReadAllText(path).Should().Be(saved);
        Directory.Delete(path + ".tmp");

        profile.MarkReviewed([profile.Get(Original.Id)], all: false, out _).Should().BeTrue();
        profile.Entries.Should().BeSameAs(entries);
        profile.ReviewVersion.Should().BeGreaterThan(version);
        var restarted = new CollectionProfile(path, Fetch);
        restarted.Changes.Keys.Should().Equal(second.Id);
        restarted.Unfollow(second.Id).Should().BeTrue();
        restarted.Follow(second.Id);
        restarted.Changes.Should().BeEmpty();
        new CollectionProfile(path, Fetch).Changes.Should().BeEmpty();

        void Refresh()
        {
            profile.Recheck(Original.Id);
            profile.Recheck(second.Id);
            profile.Update();
        }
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
        var renamed = moved with { Title = "New name" };
        secondSnapshot = second with { Members = [Mod(7), renamed] };
        profile.Recheck(Original.Id);
        profile.Recheck(second.Id);
        profile.Update();

        var row = profile.ReviewMods().Should().ContainSingle().Which;
        row.Subscription.Should().BeTrue();
        row.Summary.Should().Be("+ Added · − Removed");
        profile.ReviewMods(Original.Id).Should().ContainSingle().Which.Protection.Should().Be("Second");

        profile.SetIgnored(moved.Id, true).Should().BeTrue();
        var ignoredRemoval = profile.ReviewMods().Should().ContainSingle().Which;
        ignoredRemoval.Summary.Should().Be("− Removed");
        ignoredRemoval.Protection.Should().Be("Second");
        profile.Changes.Keys.Should().Equal(Original.Id);
        Actions(profile).Should().BeEmpty();
        profile.SetIgnored(moved.Id, false).Should().BeTrue();
        Actions(profile).Should().Equal((moved.Id, true));
    }

    [TestMethod]
    public void IgnoredRemovalsStayVisibleAndUnignoreRestoresUnsubscribeEligibility()
    {
        var removed = Mod(3);
        var second = new WorkshopCollection(202, "Second", [removed]);
        var firstNow = Original with { Members = [Mod(1), Mod(2)] };
        var secondNow = second with { Members = [] };
        var initial = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? Original : second));
        initial.Follow(Original.Id);
        initial.Follow(second.Id);
        initial.Update();
        Task<WorkshopCollection> Fetch(ulong id) => Task.FromResult(id == Original.Id ? firstNow : secondNow);
        var profile = new CollectionProfile(path, Fetch);
        profile.Update();
        Actions(profile).Should().Equal((removed.Id, false));

        profile.SetIgnored(removed.Id, true).Should().BeTrue();
        var row = profile.ReviewMods().Should().ContainSingle().Which;
        row.Summary.Should().Be("− Removed");
        row.Subscription.Should().BeNull();
        profile.ReviewDeltas().Should().BeEquivalentTo(new ReviewDelta[]
        {
            new(Original.Id, new(removed, null)), new(second.Id, new(removed, null))
        });
        profile.IgnoredEntries().Should().Equal((removed.Id, removed.Title));
        profile.Get(Original.Id).Members.Should().Equal(firstNow.Members);

        var restarted = new CollectionProfile(path, Fetch);
        restarted.ReviewMods().Should().ContainSingle().Which.Subscription.Should().BeNull();
        restarted.ReviewDeltas(second.Id).Should().Equal(new ReviewDelta(second.Id, new(removed, null)));
        restarted.SetIgnored(removed.Id, false).Should().BeTrue();
        Actions(restarted).Should().Equal((removed.Id, false));
        restarted.ReviewMods().Should().ContainSingle().Which.Deltas.Should().HaveCount(2);
        var confirmed = restarted.ReviewDeltas().ToHashSet();
        restarted.ConfirmedReviewRemovals(0, confirmed).Should().Equal(removed.Id);
        restarted.ConfirmedReviewRemovals(second.Id, restarted.ReviewDeltas(Original.Id).ToHashSet()).Should().BeEmpty();
        var unignoredRestart = new CollectionProfile(path, Fetch);
        Actions(unignoredRestart).Should().Equal((removed.Id, false));
    }

    [TestMethod]
    public void ConfirmedRemovalRequiresACurrentExactDeltaButDispatchSurvivesAcknowledgment()
    {
        FollowOriginal();
        var removed = Mod(3);
        var latest = Original with { Members = [Mod(1), Mod(2)] };
        var profile = new CollectionProfile(path, _ => Task.FromResult(latest));
        profile.Update();
        var row = profile.ReviewMods().Single();
        var confirmed = row.Deltas.ToHashSet();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().Equal(removed.Id);

        profile.MarkReviewed([profile.Get(Original.Id)], all: false, out _).Should().BeTrue();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().BeEmpty();
        profile.CanDispatchReviewRemoval(removed.Id).Should().BeTrue();

        latest = Original with { Members = [Mod(1), Mod(2), removed with { Title = "New name" }] };
        profile.Recheck(Original.Id);
        profile.Update();
        profile.MarkReviewed([profile.Get(Original.Id)], all: false, out _).Should().BeTrue();
        latest = Original with { Members = [Mod(1), Mod(2)] };
        profile.Recheck(Original.Id);
        profile.Update();
        profile.ReviewMods().Should().ContainSingle().Which.Subscription.Should().BeFalse();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().BeEmpty();
    }

    [TestMethod]
    public void ConfirmationAndDispatchRejectGlobalIgnoreAndNewProtectionAcrossCollections()
    {
        FollowOriginal();
        var removed = Mod(3);
        var firstNow = Original with { Members = [Mod(1), Mod(2)] };
        var second = new WorkshopCollection(202, "Second", [removed]);
        var profile = new CollectionProfile(path, id => Task.FromResult(id == Original.Id ? firstNow : second));
        profile.Update();
        var confirmed = profile.ReviewDeltas(Original.Id).ToHashSet();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().Equal(removed.Id);
        profile.CanDispatchReviewRemoval(removed.Id).Should().BeTrue();

        profile.SetIgnored(removed.Id, true).Should().BeTrue();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().BeEmpty();
        profile.CanDispatchReviewRemoval(removed.Id).Should().BeFalse();
        profile.SetIgnored(removed.Id, false).Should().BeTrue();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().Equal(removed.Id);

        profile.Follow(second.Id);
        profile.Update();
        profile.ConfirmedReviewRemovals(Original.Id, confirmed).Should().BeEmpty();
        profile.CanDispatchReviewRemoval(removed.Id).Should().BeFalse();
    }

    [TestMethod]
    public void RestartRestoresUnreviewedDiffAndRevertsToBaseline()
    {
        FollowOriginal();
        var changed = new CollectionProfile(path, _ => Task.FromResult(Changed));
        changed.Update();

        var failedRefresh = new CollectionProfile(path, _ => Task.FromException<WorkshopCollection>(new HttpRequestException()));
        failedRefresh.Changes[Original.Id].After.Members.Should().Equal(Changed.Members);
        failedRefresh.Update();
        failedRefresh.Changes.Should().ContainKey(Original.Id);

        var equalRefresh = new CollectionProfile(path, _ => Task.FromResult(Changed));
        equalRefresh.Update();
        equalRefresh.Changes.Should().ContainKey(Original.Id);

        var reverted = new CollectionProfile(path, _ => Task.FromResult(Original));
        reverted.Update();
        reverted.Changes.Should().BeEmpty();
        reverted.Get(Original.Id).Members.Should().Equal(Original.Members);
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
        restarted.Changes.Should().BeEmpty();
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
        restarted.Changes.Should().BeEmpty();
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
        const string saved = "<Collections><Collection id=\"101\"><Title>Current</Title><Members /><Reviewed><Members /></Reviewed></Collection></Collections>";
        File.WriteAllText(path, saved);

        var profile = new CollectionProfile(path, _ => Task.FromResult(Original));

        profile.LoadError.Should().NotBeNull();
        profile.All.Should().BeEmpty();
        File.ReadAllText(path).Should().Be(saved);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DuplicatePublishedIdsRejectCurrentAndReviewedSnapshotsWithoutRewritingOrMigrating(bool legacy, bool reviewed)
    {
        var duplicate = Mod(1) with { Title = "Conflicting item", IsCollection = reviewed };
        WorkshopMember[] members = [Mod(1), duplicate];
        var source = legacy ? Path.ChangeExtension(path, ".json") : path;
        string saved;
        if (legacy)
        {
            var entry = new CollectionProfileStore.SavedCollection(Original.Id, Original.Title, reviewed ? Original.Members : members,
                Reviewed: reviewed ? new("Reviewed", members) : null);
            saved = System.Text.Json.JsonSerializer.Serialize(new[] { entry });
        }
        else
        {
            var items = new XElement("Members", members.Select(member => new XElement("Member",
                new XAttribute("id", member.Id), new XAttribute("collection", member.IsCollection), new XElement("Title", member.Title))));
            saved = new XElement("Collections", new XElement("Collection", new XAttribute("id", Original.Id),
                new XElement("Title", Original.Title), reviewed ? new XElement("Members") : items,
                reviewed ? new XElement("Reviewed", new XElement("Title", "Reviewed"), items) : null)).ToString();
        }
        File.WriteAllText(source, saved);

        var profile = new CollectionProfile(path, _ => Task.FromResult(Original));
        profile.LoadError.Should().NotBeNull();
        profile.All.Should().BeEmpty();
        profile.Follow(Original.Id);
        profile.Update();
        File.ReadAllText(source).Should().Be(saved);
        if (legacy)
            File.Exists(path).Should().BeFalse();
    }

    [TestMethod]
    public void OrphanedAlwaysIgnoredIdsSurviveRestartAndCanBeRemoved()
    {
        var profile = new CollectionProfile(path, _ => Task.FromResult(Original));
        profile.SetIgnored(9001, true).Should().BeTrue();
        var restarted = new CollectionProfile(path, _ => Task.FromResult(Original));

        restarted.IgnoredEntries().Should().Equal((9001UL, (string)null));
        restarted.SetIgnored(9001, false).Should().BeTrue();
        new CollectionProfile(path, _ => Task.FromResult(Original)).IgnoredEntries().Should().BeEmpty();
    }

    private void SaveCollections(params ulong[] ids) => new XElement("Collections", ids.Select(id =>
        new XElement("Collection", new XAttribute("id", id), new XElement("Title", $"Collection {id}"),
            new XElement("Members")))).Save(path);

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
