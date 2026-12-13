using System;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionSubscriptionSelectionTests
{
    private static readonly WorkshopMember[] Members =
    [
        new(1, "Available", false, true),
        new(2, "Available too", false, true),
        new(3, "Ignored", false, true),
        new(4, "Collection", true, true),
        new(5, "Unavailable", false, false),
        new(6, "Already subscribed", false, true)
    ];

    [TestMethod]
    public void DefaultAndSelectAllSkipIgnoredAndIneligibleMods()
    {
        var selection = new CollectionSubscriptionSelection();
        Refresh(selection, Members, id => id == 3, id => id != 6);
        selection.SelectedIds().Should().BeEquivalentTo(new ulong[] { 1, 2 });

        selection.SetSelected(2, false);
        selection.SelectedCount.Should().Be(1);
        selection.SelectedIds().Should().Equal(1UL);

        selection.SetAll(true);
        selection.SelectedCount.Should().Be(2);
        selection.SelectedIds().Should().BeEquivalentTo(new ulong[] { 1, 2 });
    }

    [TestMethod]
    public void ClearAllowsPickingOnlySomeAndRefreshDropsNewlyIgnoredOrSubscribedMods()
    {
        var selection = new CollectionSubscriptionSelection();
        Refresh(selection, Members, id => id == 3, id => id != 6);
        selection.SetAll(false);
        selection.SetSelected(2, true);
        selection.SelectedIds().Should().Equal(2UL);

        Refresh(selection, Members, id => id is 2 or 3, id => id is not (1 or 6));
        selection.SelectedIds().Should().BeEmpty();
        selection.SelectedCount.Should().Be(0);

        Refresh(selection, Members, id => id == 3, id => id is not (1 or 6));
        selection.SelectedIds().Should().Equal(2UL);
    }

    [TestMethod]
    public void SelectAllIncludesEligibleItemsBeyondTheVisibleRowsAndRetainsExceptionsAcrossRefresh()
    {
        var selection = new CollectionSubscriptionSelection();
        var members = new WorkshopMember[300];
        for (var index = 0; index < members.Length; index++)
            members[index] = new((ulong)index + 1, $"Mod {index + 1}", false, true);

        Refresh(selection, members, _ => false, _ => true);
        selection.SetAll(false);
        selection.SetSelected(1, true);
        Refresh(selection, members, _ => false, _ => true);
        selection.SelectedIds().Should().Equal(1UL);

        selection.SetAll(true);
        selection.SelectedIds().Should().HaveCount(300).And.Contain(300UL);
        selection.SetSelected(300, false);
        Refresh(selection, members, id => id == 300, _ => true);
        Refresh(selection, members, _ => false, _ => true);
        selection.SelectedIds().Should().HaveCount(299).And.NotContain(300UL);
    }

    [TestMethod]
    public void HiddenCountExcludesUnavailableAndDeselectedItems()
    {
        var selection = new CollectionSubscriptionSelection();
        Refresh(selection, Members, id => id == 3, id => id != 6);
        WorkshopMember[] shown = [Members[0], Members[2], Members[4]];

        selection.CountHidden(shown).Should().Be(1);
        selection.SetSelected(2, false);
        selection.CountHidden(shown).Should().Be(0);
        selection.SetAll(false);
        selection.SetSelected(2, true);
        selection.CountHidden(shown).Should().Be(1);
    }

    private static void Refresh(CollectionSubscriptionSelection selection, WorkshopMember[] members,
        Func<ulong, bool> isIgnored, Func<ulong, bool> canSubscribe)
    {
        selection.ClearEligibility();
        foreach (var member in members)
            if (!member.IsCollection && member.Available && !isIgnored(member.Id) && canSubscribe(member.Id))
                selection.AddEligible(member.Id);
    }
}
