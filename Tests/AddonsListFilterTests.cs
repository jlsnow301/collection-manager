using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class AddonsListFilterTests
{
    [TestMethod]
    public void MineIncludesLocalAndWorkshopModsOutsideAllFollowedCollections()
    {
        var filter = new AddonsListFilter();
        filter.Update(0,
        [
            new(1, "First", [new(10, "Mod", false, true), new(11, "Unavailable mod", false, false), new(20, "Nested", true, true)]),
            new(2, "Second", [new(12, "Mod", false, true)])
        ]);

        filter.Includes(0).Should().BeTrue();
        filter.Includes(20).Should().BeTrue();
        filter.Includes(21).Should().BeTrue();
        filter.Includes(10).Should().BeFalse();
        filter.Includes(11).Should().BeFalse();
        filter.Includes(12).Should().BeFalse();
    }

    [TestMethod]
    public void FollowedFilterUsesDirectMembersFromTheLatestSnapshot()
    {
        var filter = new AddonsListFilter();
        WorkshopCollection other = new(2, "Second", [new(12, "Other mod", false, true)]);
        filter.Update(1, [new(1, "First", [new(10, "Original mod", false, true)]), other]);

        filter.Includes(10).Should().BeTrue();
        filter.Includes(0).Should().BeFalse();
        filter.Includes(12).Should().BeFalse();

        filter.Update(1, [new(1, "Updated", [new(11, "Replacement mod", false, false), new(20, "Nested", true, true)]), other]);

        filter.Label.Should().Be("Updated");
        filter.Includes(10).Should().BeFalse();
        filter.Includes(11).Should().BeTrue();
        filter.Includes(20).Should().BeFalse();
    }

    [TestMethod]
    public void UnfollowingTheChosenCollectionFallsBackToAll()
    {
        var filter = new AddonsListFilter();
        filter.Update(1, [new(1, "First", [new(10, "Mod", false, true)])]);

        filter.Update(1, []);

        filter.Id.Should().BeNull();
        filter.Includes(10).Should().BeTrue();
        filter.Includes(0).Should().BeTrue();
        filter.Includes(12).Should().BeTrue();
    }
}
