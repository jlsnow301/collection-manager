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
        selection.Refresh(Members, id => id == 3, id => id != 6);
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
        selection.Refresh(Members, id => id == 3, id => id != 6);
        selection.SetAll(false);
        selection.SetSelected(2, true);
        selection.SelectedIds().Should().Equal(2UL);

        selection.Refresh(Members, id => id is 2 or 3, id => id is not (1 or 6));
        selection.SelectedIds().Should().BeEmpty();
        selection.SelectedCount.Should().Be(0);

        selection.Refresh(Members, id => id == 3, id => id is not (1 or 6));
        selection.SelectedIds().Should().Equal(2UL);
    }
}
