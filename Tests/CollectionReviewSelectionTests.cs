using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionReviewSelectionTests
{
    [TestMethod]
    public void RemovalsAreOptInAndAReplacementDeltaNeedsNewConsent()
    {
        var selection = new CollectionReviewSelection();
        var addition = Row(10, new ModChange(null, Member(1)), subscribe: true);
        var removal = Row(10, new ModChange(Member(2), null), subscribe: false);
        selection.Add(addition, null, null);
        selection.Add(removal, null, null);
        selection.Chosen(true).Should().Equal(addition);
        selection.Chosen(false).Should().BeEmpty();

        selection.SetAll(true);
        selection.Chosen(false).Should().Equal(removal);

        selection.ClearEligibility();
        var refreshedRemoval = Row(10, new ModChange(Member(2) with { Title = "Renamed" }, null), subscribe: false);
        selection.Add(refreshedRemoval, null, null);
        selection.Chosen(false).Should().BeEmpty();
    }

    [TestMethod]
    public void AcknowledgingOneSourceKeepsChoicesForOutstandingChangesElsewhere()
    {
        var selection = new CollectionReviewSelection();
        var addition = Row(10, new ModChange(null, Member(1)), subscribe: true);
        var otherAddition = Row(20, new ModChange(null, Member(1)), subscribe: true);
        var removal = Row(10, new ModChange(Member(2), null), subscribe: false);
        selection.Add(addition, null, null);
        selection.Add(removal, null, null);
        selection.SetChosen(addition, false);
        selection.SetChosen(removal, true);
        selection.Acknowledge([addition.Deltas[0], removal.Deltas[0]], otherAddition.Deltas);

        selection.ClearEligibility();
        selection.Add(otherAddition, null, null);
        selection.Add(removal, null, null);
        selection.Chosen(true).Should().BeEmpty();
        selection.Chosen(false).Should().BeEmpty();

        selection.Acknowledge([otherAddition.Deltas[0]], []);
        selection.ClearEligibility();
        selection.Add(addition, null, null);
        selection.Chosen(true).Should().Equal(addition);
    }

    [TestMethod]
    public void BulkSelectionSkipsRowsBlockedBySteam()
    {
        var selection = new CollectionReviewSelection();
        var blocked = Row(10, new ModChange(null, Member(1)), subscribe: true);
        var available = Row(10, new ModChange(Member(2), null), subscribe: false);
        selection.Add(blocked, "Request pending", "Request pending");
        selection.Add(available, null, null);
        selection.SetAll(true);
        selection.Chosen(true).Should().BeEmpty();
        selection.Chosen(false).Should().Equal(available);
    }

    private static WorkshopMember Member(ulong id) => new(id, $"Mod {id}", false, true);

    private static ReviewMod Row(ulong source, ModChange change, bool subscribe) =>
        new(change.Mod, [new ReviewDelta(source, change)], subscribe, subscribe ? "+ Added" : "− Removed", null);
}
