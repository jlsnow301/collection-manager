using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionPresetTests
{
    private DirectoryInfo directory;
    private string presetPath;
    private string profilePath;

    [TestInitialize]
    public void CreateProfileDirectory()
    {
        directory = Directory.CreateTempSubdirectory("collection-preset-tests-");
        presetPath = Path.Combine(directory.FullName, CollectionPreset.FileName);
        profilePath = Path.Combine(directory.FullName, "Collections.xml");
    }

    [TestCleanup]
    public void RemoveProfileDirectory() => directory.Delete(recursive: true);

    [TestMethod]
    public void PresetUpdatesAddMissingFollowsWithoutRestoringUnfollowedOrRemovingExistingFollows()
    {
        List<ulong> fetched = [];
        Task<WorkshopCollection> Fetch(ulong id)
        {
            fetched.Add(id);
            return Task.FromResult(new WorkshopCollection(id, $"Collection {id}", []));
        }

        var firstBoot = new CollectionProfile(profilePath, Fetch);
        firstBoot.Follow(8);
        WritePreset("101\n 202\t101");
        firstBoot.FollowPreset(CollectionPreset.Read(presetPath));
        firstBoot.Update();
        firstBoot.All.Select(collection => collection.Id).Should().BeEquivalentTo(new[] { 8UL, 101UL, 202UL });
        fetched.Should().Equal(8UL, 101UL, 202UL);
        firstBoot.Changes.Should().BeEmpty();
        firstBoot.Unfollow(101).Should().BeTrue();

        fetched.Clear();
        WritePreset("101 303");
        var nextBoot = new CollectionProfile(profilePath, Fetch);
        nextBoot.FollowPreset(CollectionPreset.Read(presetPath));
        nextBoot.Update();
        nextBoot.All.Select(collection => collection.Id).Should().BeEquivalentTo(new[] { 8UL, 202UL, 303UL });
        fetched.Should().BeEquivalentTo(new[] { 8UL, 202UL, 303UL });
        nextBoot.Entries.Should().Contain(entry => entry.Unfollowed && entry.Preview.Id == 101);
        nextBoot.Changes.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("101 invalid")]
    [DataRow("101 0")]
    [DataRow("101 18446744073709551616")]
    public void InvalidPresetDoesNotPartiallyFollowItsValidIds(string ids)
    {
        WritePreset(ids);
        var fetched = new List<ulong>();
        var profile = new CollectionProfile(profilePath, id =>
        {
            fetched.Add(id);
            return Task.FromResult(new WorkshopCollection(id, $"Collection {id}", []));
        });

        Assert.ThrowsException<InvalidDataException>(() => profile.FollowPreset(CollectionPreset.Read(presetPath)));
        profile.Update();
        fetched.Should().BeEmpty();
        profile.All.Should().BeEmpty();
    }

    [TestMethod]
    public void LegacyStateMigratesOnceWithUnreviewedChangesAndSourceFreeIgnores()
    {
        var before = new WorkshopCollection(101, "Original", [new(1, "Original mod", false, true)]);
        var after = before with { Title = "Current & More", Members = [new(2, "Current mod", false, true)] };
        var archived = new WorkshopCollection(202, "Archived", []);
        var legacyProfile = Path.ChangeExtension(profilePath, ".json");
        var legacyIgnored = Path.ChangeExtension(profilePath, ".ignored.json");
        var savedCollections = JsonSerializer.Serialize(new object[]
        {
            new { after.Id, after.Title, after.Members, Reviewed = new { before.Title, before.Members } },
            new { archived.Id, archived.Title, archived.Members, Unfollowed = true }
        });
        const string savedIgnored = "{\"Ids\":[2],\"Sources\":{\"2\":{\"Id\":101,\"Title\":\"Current & More\"}}}";
        File.WriteAllText(legacyProfile, savedCollections);
        File.WriteAllText(legacyIgnored, savedIgnored);

        var migrated = new CollectionProfile(profilePath, _ => Task.FromResult(after));
        migrated.Changes[101].Before.Members.Should().Equal(before.Members);
        migrated.Changes[101].After.Members.Should().Equal(after.Members);
        migrated.IgnoredEntries().Should().Equal((2UL, "Current mod"));
        XElement.Load(Path.ChangeExtension(profilePath, ".ignored.xml")).Elements("Mod")
            .Should().ContainSingle().Which.HasElements.Should().BeFalse();
        File.ReadAllText(legacyProfile).Should().Be(savedCollections);
        File.ReadAllText(legacyIgnored).Should().Be(savedIgnored);

        File.WriteAllText(legacyProfile, "[]");
        File.WriteAllText(legacyIgnored, "[]");
        var restarted = new CollectionProfile(profilePath, _ => Task.FromResult(after));
        restarted.Changes[101].After.Title.Should().Be(after.Title);
        restarted.Changes[101].Before.Title.Should().Be(before.Title);
        restarted.Entries.Should().Contain(entry => entry.Unfollowed && entry.Preview.Id == archived.Id);
        restarted.IgnoredEntries().Should().Equal((2UL, "Current mod"));
    }

    private void WritePreset(string ids) => File.WriteAllText(presetPath,
        $"<CollectionPreset><collectionIds>{ids}</collectionIds></CollectionPreset>");
}
