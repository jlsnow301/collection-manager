using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class WorkshopCollectionsTests
{
    [DataRow(" 3521297585 ")]
    [DataRow("https://steamcommunity.com/sharedfiles/filedetails/?id=3521297585&searchtext=mods")]
    [DataRow("https://www.steamcommunity.com/workshop/filedetails/?l=english&id=3521297585")]
    [TestMethod]
    public void AcceptsWorkshopIdentifiers(string input)
    {
        WorkshopCollections.TryParseId(input, out var id).Should().BeTrue();
        id.Should().Be(3521297585UL);
    }

    [DataRow("")]
    [DataRow("0")]
    [DataRow("18446744073709551616")]
    [DataRow("https://steamcommunity.com.example/sharedfiles/filedetails/?id=3521297585")]
    [DataRow("https://steamcommunity.com/sharedfiles/filedetails/?id=3521297585&%69d=3521319712")]
    [DataRow("https://steamcommunity.com/sharedfiles/browse/?id=3521297585")]
    [TestMethod]
    public void RejectsInvalidOrAmbiguousIdentifiers(string input)
    {
        WorkshopCollections.TryParseId(input, out _).Should().BeFalse();
    }
}
