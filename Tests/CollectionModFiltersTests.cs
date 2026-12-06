using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionModFiltersTests
{
    private static readonly WorkshopMember[] Members =
    [
        new(1, "Enabled mod", false, true),
        new(2, "Disabled mod", false, true),
        new(3, "Nested collection", true, true),
        new(4, "Missing mod", false, true),
        new(5, "Ignored mod", false, true),
        new(6, "Downloading patch", false, true),
        new(7, "Unavailable mod", false, false),
        new(8, "Unavailable ignored mod", false, false),
        new(9, "Unavailable collection", true, false),
        new(10, "Unavailable installed mod", false, false)
    ];

    [DataRow((int)CollectionModFilter.Missing, new ulong[] { 4, 6 }, new ulong[] { })]
    [DataRow((int)CollectionModFilter.Invalid, new ulong[] { 7, 8, 10 }, new ulong[] { 9 })]
    [DataRow((int)CollectionModFilter.All, new ulong[] { 1, 2, 4, 5, 6, 7, 8, 10 }, new ulong[] { 3, 9 })]
    [DataRow((int)CollectionModFilter.Ignored, new ulong[] { 5, 8 }, new ulong[] { })]
    [TestMethod]
    public void ViewsKeepWorkshopOrderAndFilterModsAndNestedCollectionsSeparately(int filter, ulong[] expectedMods, ulong[] expectedNested)
    {
        var visible = new List<WorkshopMember>();
        var nested = new List<WorkshopMember>();

        CollectionModFilters.Apply(Members, visible, nested, (CollectionModFilter)filter,
            id => id is 1 or 2 or 10, id => id is 3 or 5 or 8 or 9);

        visible.Select(member => member.Id).Should().Equal(expectedMods);
        nested.Select(member => member.Id).Should().Equal(expectedNested);
    }

    [TestMethod]
    public void MissingDropsModsWhenInstalledOrIgnoredAndRestoresUnignoredMods()
    {
        var visible = new List<WorkshopMember>();
        var members = new[] { Members[3], Members[5] };
        var nested = new List<WorkshopMember>();
        CollectionModFilters.Apply(members, visible, nested, CollectionModFilter.Missing, _ => false, _ => false);
        visible.Select(member => member.Id).Should().Equal(4UL, 6UL);

        CollectionModFilters.Apply(members, visible, nested, CollectionModFilter.Missing, id => id == 4, id => id == 6);
        visible.Should().BeEmpty();

        CollectionModFilters.Apply(members, visible, nested, CollectionModFilter.Missing, id => id == 4, _ => false);
        visible.Select(member => member.Id).Should().Equal(6UL);
    }

    [TestMethod]
    public void IgnoredShowsBothInstalledAndUninstalledMods()
    {
        var visible = new List<WorkshopMember>();
        var nested = new List<WorkshopMember>();

        CollectionModFilters.Apply(Members, visible, nested, CollectionModFilter.Ignored,
            id => id == 1, id => id is 1 or 3 or 5);

        visible.Select(member => member.Id).Should().Equal(1UL, 5UL);
        nested.Should().BeEmpty();
    }

    [TestMethod]
    public void CollectionContainingOnlyNestedCollectionsHasNoModRows()
    {
        var visible = new List<WorkshopMember>();
        var nested = new List<WorkshopMember>();
        WorkshopMember[] members = [Members[2], new(7, "Unavailable collection", true, false)];

        CollectionModFilters.Apply(members, visible, nested, CollectionModFilter.All, _ => false, _ => false);

        visible.Should().BeEmpty();
        nested.Select(member => member.Id).Should().Equal(3UL, 7UL);
    }

    [TestMethod]
    public void WarningCountsAllUnavailableItemsEvenWhenNoneAreVisible()
    {
        var visible = new List<WorkshopMember>();
        var nested = new List<WorkshopMember>();

        CollectionModFilters.Apply(Members, visible, nested, CollectionModFilter.Invalid,
            id => id == 10, id => id == 8, "no matches");

        visible.Should().BeEmpty();
        nested.Should().BeEmpty();
        CollectionModFilters.CountUnavailable(Members).Should().Be(4);
        CollectionModFilters.CountUnavailable([Members[2], Members[4]]).Should().Be(0);
    }

    [TestMethod]
    public void SearchNarrowsMissingWithoutShowingInstalledOrIgnoredMatches()
    {
        var visible = new List<WorkshopMember>();
        var nested = new List<WorkshopMember>();
        CollectionModFilters.Apply(Members, visible, nested, CollectionModFilter.Missing,
            id => id is 1 or 2, id => id == 5, "MOD");

        visible.Select(member => member.Id).Should().Equal(4UL);
        nested.Should().BeEmpty();
    }
}
