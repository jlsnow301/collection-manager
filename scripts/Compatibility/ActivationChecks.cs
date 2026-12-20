using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using static Program;

internal static class ActivationChecks
{
    internal static void Run(Assembly mod, GameFixture fixture)
    {
        var rows = GameFixture.InstallMods(["brrainz.harmony", "ludeon.rimworld", "ludeon.rimworld.royalty", "shadowh4nd.collections",
            "fixture.base", "fixture.other", "fixture.root", "fixture.library", "fixture.ignored", "fixture.invalid"]);
        var original = rows.Take(6).Select(row => row.PackageId).ToList();
        ModsConfig.SetActiveToList(original);
        rows[6].Dependencies.Add(new ModDependency { packageId = "Fixture.Library" });
        rows[7].Dependencies.Add(new ModDependency { packageId = "fixture.absent", alternativePackageIds = ["fixture.base"] });
        var member = mod.GetType("Collections.WorkshopMember", true);
        var collection = mod.GetType("Collections.WorkshopCollection", true);
        var plan = mod.GetType("Collections.CollectionActivation", true);
        var dialog = mod.GetType("Collections.CollectionActivationDialog", true);
        var createMember = AccessTools.Constructor(member, [typeof(ulong), typeof(string), typeof(bool), typeof(bool)]);
        var createCollection = AccessTools.Constructor(collection, [typeof(ulong), typeof(string), member.MakeArrayType()]);
        var createPlan = AccessTools.Constructor(plan, [collection, typeof(bool), typeof(Func<ulong, bool>)]);
        var apply = Method(plan, "TryApply");
        Func<ulong, bool> ignored = id => id == 9;

        object Snapshot(params ulong[] ids)
        {
            var members = Array.CreateInstance(member, ids.Length);
            for (var i = 0; i < ids.Length; i++)
                members.SetValue(createMember.Invoke([ids[i], $"Item {ids[i]}", ids[i] == 12, ids[i] != 10]), i);
            return createCollection.Invoke([50UL, "Fixture", members]);
        }

        var snapshot = Snapshot(7, 9, 10, 11, 12);
        object Preview(bool only) => createPlan.Invoke([snapshot, only, ignored]);
        bool Apply(object preview) => (bool)apply.Invoke(preview, null);
        void Expect(IEnumerable<ModMetaData> expected)
        {
            if (!ModsConfig.ActiveModsInLoadOrder.SequenceEqual(expected))
                throw new InvalidOperationException($"Unexpected active mods: {string.Join(", ", ModsConfig.ActiveModsInLoadOrder.Select(row => row.PackageId))}");
        }

        var replace = Preview(true);
        fixture.CheckPreview(AccessTools.Constructor(dialog, [collection, typeof(bool), plan, typeof(Func<bool>)]).Invoke(
            [snapshot, true, replace, (Func<bool>)(() => Apply(replace))]));
        Expect(rows.Take(6));
        if (!Apply(Preview(false)) || Apply(replace))
            throw new InvalidOperationException("Additive activation failed or stale replacement applied.");
        Expect([.. rows.Take(6), rows[7], rows[6]]);
        ModsConfig.SetActiveToList(original);
        if (Apply(createPlan.Invoke([Snapshot(9, 11, 12), true, ignored])))
            throw new InvalidOperationException("An empty collection cleared enabled mods.");
        rows[7].Dependencies.Add(new ModDependency { packageId = "fixture.ignored" });
        if (Apply(Preview(true)))
            throw new InvalidOperationException("Ignored dependency was silently enabled.");
        rows[7].Dependencies.RemoveAt(1);
        Expect(rows.Take(6));
        if (!Apply(Preview(true)))
            throw new InvalidOperationException("Replacement failed.");
        Expect([.. rows.Take(5), rows[7], rows[6]]);
        var page = new Page_ModsConfig();
        Method(mod.GetType("Collections.AddonsPage", true), "ShowAll", typeof(Page_ModsConfig)).Invoke(null, [page]);
        var lists = ((List<ModMetaData>, List<ModMetaData>))Method(typeof(Page_ModsConfig), "ModListsInOrder").Invoke(page, null);
        if (!lists.Item1.SequenceEqual(ModsConfig.ActiveModsInLoadOrder) || !lists.Item2.Contains(rows[5]) || Apply(Preview(true)))
            throw new InvalidOperationException("Addons did not reflect the replacement or repeated apply was allowed.");
        Console.WriteLine("PASS activation preview, additive, replacement, protected mods, dependencies, skips, stale and empty guards, Addons refresh.");
    }
}
