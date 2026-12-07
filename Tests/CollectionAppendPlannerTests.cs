using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class CollectionAppendPlannerTests
{
    private sealed record InstalledMod(ulong Id, string PackageId);

    [TestMethod]
    public void BuildPreservesCollectionOrderAndSkipsMissingIgnoredNestedAndDuplicateMods()
    {
        var active = new List<InstalledMod> { new(100, "active.package") };
        var installed = new Dictionary<ulong, InstalledMod>
        {
            [1] = new(1, "first.package"),
            [2] = new(2, "first.package"),
            [7] = new(7, "last.package")
        };
        var collections = new[]
        {
            new WorkshopCollection(10, "First", [
                new(1, "First mod", false, true),
                new(2, "Same package", false, true),
                new(3, "Nested", true, true),
                new(4, "Unavailable", false, false),
                new(5, "Ignored", false, true),
                new(6, "Not installed", false, true),
                new(8, "Unavailable and ignored", false, false)
            ]),
            new WorkshopCollection(11, "Second", [
                new(1, "Repeated ID", false, true),
                new(7, "Last mod", false, true)
            ])
        };

        var plan = CollectionAppendPlanner.Build(collections, active,
            id => installed.GetValueOrDefault(id), mod => mod.PackageId, mod => mod.Id, id => id is 5 or 8);

        plan.Additions.Select(mod => mod.Id).Should().Equal(1, 7);
        plan.Rows.Select(row => row.Status).Should().Equal(
            CollectionAppendStatus.Append,
            CollectionAppendStatus.Duplicate,
            CollectionAppendStatus.NestedCollection,
            CollectionAppendStatus.Unavailable,
            CollectionAppendStatus.Ignored,
            CollectionAppendStatus.NotInstalled,
            CollectionAppendStatus.Unavailable,
            CollectionAppendStatus.Duplicate,
            CollectionAppendStatus.Append);
        plan.Rows[6].Detail.Should().Contain("also ignored");
        active.Select(mod => mod.Id).Should().Equal(100);
    }

    [TestMethod]
    public void BuildDoesNotAddModsAlreadyEnabledByWorkshopOrPackageId()
    {
        var active = new[] { new InstalledMod(100, "active.package") };
        var installed = new Dictionary<ulong, InstalledMod>
        {
            [100] = new(100, "different.package"),
            [101] = new(101, "active.package"),
            [102] = new(102, "new.package")
        };
        var collection = new WorkshopCollection(10, "Collection", [
            new(100, "Enabled ID", false, true),
            new(101, "Enabled package", false, true),
            new(102, "New", false, true)
        ]);

        var plan = CollectionAppendPlanner.Build([collection], active,
            id => installed.GetValueOrDefault(id), mod => mod.PackageId, mod => mod.Id, _ => false);

        plan.Rows.Select(row => row.Status).Should().Equal(
            CollectionAppendStatus.AlreadyEnabled,
            CollectionAppendStatus.AlreadyEnabled,
            CollectionAppendStatus.Append);
        plan.Additions.Select(mod => mod.Id).Should().Equal(102);
    }
}
