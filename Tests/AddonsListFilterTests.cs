using System.Collections.Generic;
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

    [TestMethod]
    public void ProjectionPreservesNativeOrderAndReplacesRowsByReference()
    {
        var cache = new AddonsListProjectionCache<TestMod>();
        cache.Filter.Update(1, [new(1, "First", [new(10, "First mod", false, true), new(30, "Third mod", false, true)])]);
        var ten = new TestMod(10);
        var twenty = new TestMod(20);
        var thirty = new TestMod(30);
        var source = new List<TestMod> { ten, twenty, thirty };

        cache.Update(source, 1, static mod => mod.Id);
        cache.Visible.Should().Equal(ten, thirty);
        source.Should().Equal(ten, twenty, thirty);

        source.Reverse();
        cache.Update(source, 1, static mod => mod.Id);
        cache.Visible.Should().Equal(thirty, ten);

        var replacement = new TestMod(30);
        source[0] = replacement;
        cache.Update(source, 1, static mod => mod.Id);
        cache.Visible.Should().Equal(replacement, ten);

        source.RemoveRange(1, 2);
        cache.Update(source, 1, static mod => mod.Id);
        cache.Visible.Should().ContainSingle().Which.Should().BeSameAs(replacement);
    }

    [TestMethod]
    public void ProjectionTracksMembershipAndResolvedIdentityForUnchangedNativeRows()
    {
        var cache = new AddonsListProjectionCache<TestMod>();
        cache.Filter.Update(1, [new(1, "First", [new(10, "First mod", false, true), new(30, "Third mod", false, true)])]);
        var ten = new TestMod(10);
        var thirty = new TestMod(30);
        TestMod[] source = [ten, thirty];

        cache.Update(source, 1, static mod => mod.Id);
        cache.Visible.Should().Equal(ten, thirty);

        thirty.Id = 40;
        cache.Update(source, 2, static mod => mod.Id);
        cache.Visible.Should().ContainSingle().Which.Should().BeSameAs(ten);

        cache.Filter.Update(1, [new(1, "Updated", [new(40, "Replacement", false, false)])]);
        cache.Update(source, 2, static mod => mod.Id);
        cache.Visible.Should().ContainSingle().Which.Should().BeSameAs(thirty);

        cache.Filter.Update(2, [new(2, "Other", [new(10, "Other mod", false, true)])]);
        cache.Update(source, 2, static mod => mod.Id);
        cache.Visible.Should().ContainSingle().Which.Should().BeSameAs(ten);
    }

    private sealed class TestMod(ulong id)
    {
        internal ulong Id { get; set; } = id;
    }
}
