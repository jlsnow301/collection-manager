using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class AddonsPaneWidthsTests
{
    [DataRow(1440f)]
    [DataRow(574f)]
    [TestMethod]
    public void DefaultPanesShareAvailableWidth(float width)
    {
        var layout = new AddonsPaneWidths();
        var available = width - AddonsPaneWidths.Gap * 2;
        var (first, second) = layout.Get(width);

        first.Should().BeApproximately(available / 3, 0.001f);
        (second - first).Should().BeApproximately(first, 0.001f);
        (available - second).Should().BeApproximately(first, 0.001f);
    }

    [TestMethod]
    public void DraggingEitherDividerKeepsTheOtherFixedAndLeavesRoomForEveryPane()
    {
        var layout = new AddonsPaneWidths();
        const float width = 1440;
        var (_, second) = layout.Get(width);

        layout.Move(width, 1, 2000);
        var (first, updatedSecond) = layout.Get(width);
        updatedSecond.Should().BeApproximately(second, 0.001f);
        (updatedSecond - first).Should().BeApproximately(210, 0.001f);

        layout.Move(width, 2, 2000);
        var (updatedFirst, lastDivider) = layout.Get(width);
        updatedFirst.Should().BeApproximately(first, 0.001f);
        (width - AddonsPaneWidths.Gap * 2 - lastDivider).Should().BeApproximately(210, 0.001f);
    }

    [TestMethod]
    public void NarrowingTheWindowDoesNotLoseThePreviousSplit()
    {
        var layout = new AddonsPaneWidths();
        layout.Move(1440, 1, 660);
        var original = layout.Get(1440);

        layout.Move(574, 2, 20);
        var (first, second) = layout.Get(574);
        (second - first).Should().BeApproximately(first, 0.001f);
        layout.Get(1440).Should().Be(original);
    }
}
