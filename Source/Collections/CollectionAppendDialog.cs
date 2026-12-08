using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionAppendDialog : Window
{
    private const float RowHeight = 48f;
    private readonly Page_ModsConfig page;
    private readonly CollectionProfile profile;
    private readonly ulong[] collectionIds;
    private readonly List<WorkshopCollection> snapshots = new();
    private Vector2 scroll;
    private CollectionAppendPlan<ModMetaData> plan;
    private WorkshopCollection[] previewSnapshots;
    private ModMetaData[] previewActiveOrder;
    private long previewIgnoreVersion = -1;
    private long previewSubscriptionVersion = -1;
    private string snapshotStatus;
    private string resultStatus;

    internal CollectionAppendDialog(Page_ModsConfig page, CollectionProfile profile, IReadOnlyList<ulong> collectionIds)
    {
        this.page = page;
        this.profile = profile;
        this.collectionIds = collectionIds?.Where(id => id != 0).Distinct().ToArray() ?? [];
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Math.Min(960, UI.screenWidth - 24), Math.Min(680, UI.screenHeight - 24));

    public override void DoWindowContents(Rect rect)
    {
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 30, 32), "Append collection mods");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0, 34, rect.width, 34),
            "Preview installed mods in collection order. Confirm only after every collection snapshot is available. Nothing is followed, downloaded, or reordered here.");

        var snapshotsReady = ResolveSnapshots();
        if (snapshotsReady && Event.current.type == EventType.Repaint)
            RefreshPlan();
        else if (!snapshotsReady)
            plan = null;

        var status = snapshotStatus ?? resultStatus ?? PlanSummary();
        if (status != null)
            Widgets.Label(new Rect(0, 70, rect.width - 102, 27), status);
        if (!snapshotsReady && collectionIds.Length != 0 && profile.LoadError == null && profile.IgnoreLoadError == null &&
             collectionIds.Any(id => profile.Error(id) != null) &&
             Widgets.ButtonText(new Rect(rect.width - 96, 70, 96, 27), "Retry check"))
        {
            foreach (var id in collectionIds)
                if (ResolveSnapshot(id) == null)
                    profile.Check(id);
        }

        var listY = 103f;
        var footerY = rect.height - 34;
        var listHeight = Math.Max(0, footerY - listY - 5);
        var viewport = new Rect(0, listY, rect.width, listHeight);
        var rows = plan?.Rows;
        var content = new Rect(0, 0, Math.Max(0, viewport.width - 16), (rows?.Count ?? 0) * RowHeight);
        Widgets.BeginScrollView(viewport, ref scroll, content);
        if (rows != null)
            for (var index = 0; index < rows.Count; index++)
                DrawRow(new Rect(0, index * RowHeight, content.width, RowHeight), rows[index]);
        Widgets.EndScrollView();

        var additions = plan?.Rows.Count(row => row.Status == CollectionAppendStatus.Append) ?? 0;
        if (Widgets.ButtonText(new Rect(rect.width - 274, footerY, 184, 30),
                additions == 1 ? "Append 1 mod" : $"Append {additions} mods", active: snapshotsReady && additions != 0))
            ConfirmAppend();
        if (Widgets.ButtonText(new Rect(rect.width - 82, footerY, 82, 30), "Close"))
            Close();
        Text.Font = oldFont;
    }

    private bool ResolveSnapshots()
    {
        snapshots.Clear();
        snapshotStatus = null;
        if (profile.LoadError is { } loadError)
        {
            snapshotStatus = loadError;
            return false;
        }
        if (profile.IgnoreLoadError is { } ignoreError)
        {
            snapshotStatus = ignoreError;
            return false;
        }
        if (collectionIds.Length == 0)
        {
            snapshotStatus = "No collection selected.";
            return false;
        }

        var pending = new List<string>();
        foreach (var id in collectionIds)
        {
            var snapshot = ResolveSnapshot(id);
            if (snapshot != null)
            {
                snapshots.Add(snapshot);
                continue;
            }
            var error = profile.Error(id);
            if (error == null && !profile.IsChecking(id))
                profile.Check(id);
            pending.Add($"{id}: {error ?? profile.Progress(id) ?? "Checking the Workshop…"}");
        }
        if (pending.Count == 0)
            return true;
        snapshotStatus = string.Join("  ·  ", pending);
        return false;
    }

    private WorkshopCollection ResolveSnapshot(ulong id) => profile.Get(id) ?? profile.GetUnfollowed(id) ?? profile.Preview(id);

    private void RefreshPlan(bool force = false)
    {
        var active = ModsConfig.ActiveModsInLoadOrder as IReadOnlyList<ModMetaData> ??
            ModsConfig.ActiveModsInLoadOrder.ToArray();
        if (!force && plan != null && SameReferences(previewSnapshots, snapshots) &&
            SameReferences(previewActiveOrder, active) && previewIgnoreVersion == profile.IgnoreVersion &&
            previewSubscriptionVersion == CollectionsIntegration.SubscriptionVersion)
            return;

        var currentSnapshots = snapshots.ToArray();
        var currentActive = active.ToArray();
        plan = BuildPlan(currentSnapshots, currentActive);
        previewSnapshots = currentSnapshots;
        previewActiveOrder = currentActive;
        previewIgnoreVersion = profile.IgnoreVersion;
        previewSubscriptionVersion = CollectionsIntegration.SubscriptionVersion;
    }

    private CollectionAppendPlan<ModMetaData> BuildPlan(IReadOnlyList<WorkshopCollection> sourceSnapshots,
        IReadOnlyList<ModMetaData> sourceActive)
    {
        var next = CollectionAppendPlanner.Build(sourceSnapshots, sourceActive, CollectionsIntegration.Installed,
            mod => mod.PackageIdNonUnique, CollectionsIntegration.PublishedFileId, profile.IsIgnored);
        if (sourceActive.Any(mod => mod == null))
        {
            for (var index = 0; index < next.Rows.Count; index++)
                if (next.Rows[index] is { Status: CollectionAppendStatus.Append } row)
                    next.Rows[index] = row with { Status = CollectionAppendStatus.Conflict, Detail = "The active load order contains a missing mod." };
        }
        else
            ValidateAdditions(next, sourceActive);
        return next;
    }

    private void ValidateAdditions(CollectionAppendPlan<ModMetaData> current, IReadOnlyList<ModMetaData> sourceActive)
    {
        var rows = current.Rows;
        var candidates = rows.Where(row => row.Status == CollectionAppendStatus.Append).ToArray();
        var active = sourceActive;

        foreach (var row in candidates)
        {
            var mod = row.Mod;
            if (!mod.VersionCompatible)
                Block(rows, mod, "This mod does not support the current game version.");
            foreach (var existing in active)
            {
                if (Incompatible(mod, existing))
                    Block(rows, mod, $"Incompatible with enabled mod: {existing.Name}.");
                if (Requires(existing, mod, active))
                    Block(rows, mod, $"Enabled mod {existing.Name} depends on this mod, which would be appended after it.");
            }
        }
        for (var left = 0; left < candidates.Length; left++)
            for (var right = left + 1; right < candidates.Length; right++)
            {
                var before = candidates[left].Mod;
                var after = candidates[right].Mod;
                if (Incompatible(before, after))
                {
                    Block(rows, before, $"Incompatible with selected mod: {after.Name}.");
                    Block(rows, after, $"Incompatible with selected mod: {before.Name}.");
                }
                CheckPairOrder(rows, before, after);
            }

        foreach (var row in candidates)
        {
            var mod = row.Mod;
            foreach (var existing in active)
                if (MustFollow(existing, mod) || MustPrecede(mod, existing))
                    Block(rows, mod, $"Load-order conflict with enabled mod: {existing.Name}.");
        }

        var addedBefore = new List<ModMetaData>();
        foreach (var row in candidates)
        {
            var mod = row.Mod;
            if (FindRow(rows, mod).Status != CollectionAppendStatus.Append)
                continue;

            foreach (var dependency in mod.Dependencies ?? [])
            {
                var ids = DependencyIds(dependency).ToArray();
                if (ids.Length == 0 || ids.Any(id => ContainsPackage(active, id) || ContainsPackage(addedBefore, id)))
                    continue;
                var later = candidates.SkipWhile(candidate => !ReferenceEquals(candidate.Mod, mod)).Skip(1)
                    .FirstOrDefault(candidate => DependencyIds(dependency).Any(id => candidate.Mod.SamePackageId(id, ignorePostfix: true)));
                var installed = ids.Select(FindInstalledPackage).FirstOrDefault(found => found != null);
                var reason = later != null
                    ? $"Dependency {DependencyName(dependency)} appears later in the selected order."
                    : installed == null
                        ? $"Required dependency is not installed: {DependencyName(dependency)}."
                        : $"Required dependency is not enabled or selected earlier: {DependencyName(dependency)}.";
                Block(rows, mod, reason);
                break;
            }
            if (FindRow(rows, mod).Status == CollectionAppendStatus.Append)
                addedBefore.Add(mod);
        }
    }

    private static void CheckPairOrder(List<CollectionAppendRow<ModMetaData>> rows,
         ModMetaData before, ModMetaData after)
    {
        if (Mentions(before.LoadAfter, after) || Mentions(before.ForceLoadAfter, after))
            Block(rows, before, $"Load-order conflict: {before.Name} must load after {after.Name}.");
        if (Mentions(after.LoadBefore, before) || Mentions(after.ForceLoadBefore, before))
            Block(rows, after, $"Load-order conflict: {after.Name} must load before {before.Name}.");
    }

    private static bool MustFollow(ModMetaData before, ModMetaData after) =>
        Mentions(before.LoadAfter, after) || Mentions(before.ForceLoadAfter, after);

    private static bool MustPrecede(ModMetaData before, ModMetaData after) =>
        Mentions(before.LoadBefore, after) || Mentions(before.ForceLoadBefore, after);

    private static bool Incompatible(ModMetaData left, ModMetaData right) =>
        Mentions(left.IncompatibleWith, right) || Mentions(right.IncompatibleWith, left);
    private static bool Requires(ModMetaData mod, ModMetaData dependency, IReadOnlyList<ModMetaData> active) =>
        (mod.Dependencies ?? []).Any(requirement =>
        {
            var ids = DependencyIds(requirement).ToArray();
            return ids.Any(id => dependency.SamePackageId(id, ignorePostfix: true)) &&
                !ids.Any(id => ContainsPackage(active, id));
        });

    private static bool Mentions(IEnumerable<string> packageIds, ModMetaData mod) => packageIds != null &&
        packageIds.Any(packageId => !string.IsNullOrWhiteSpace(packageId) && mod.SamePackageId(packageId, ignorePostfix: true));

    private static bool ContainsPackage(IEnumerable<ModMetaData> mods, string packageId) =>
        mods.Any(mod => mod != null && mod.SamePackageId(packageId, ignorePostfix: true));

    private static IEnumerable<string> DependencyIds(ModDependency dependency)
    {
        if (!string.IsNullOrWhiteSpace(dependency.packageId))
            yield return dependency.packageId;
        if (dependency.alternativePackageIds != null)
            foreach (var id in dependency.alternativePackageIds)
                if (!string.IsNullOrWhiteSpace(id))
                    yield return id;
    }

    private static string DependencyName(ModDependency dependency) => dependency.displayName ?? dependency.packageId ?? "unknown";

    private static ModMetaData FindInstalledPackage(string packageId) => string.IsNullOrWhiteSpace(packageId) ? null :
        ModLister.AllInstalledMods.FirstOrDefault(mod => mod != null && mod.SamePackageId(packageId, ignorePostfix: true));

    private static CollectionAppendRow<ModMetaData> FindRow(IReadOnlyList<CollectionAppendRow<ModMetaData>> rows,
        ModMetaData mod) => rows.First(row => ReferenceEquals(row.Mod, mod) && row.Status is CollectionAppendStatus.Append or CollectionAppendStatus.Conflict);

    private static void Block(List<CollectionAppendRow<ModMetaData>> rows, ModMetaData mod, string reason)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (!ReferenceEquals(rows[index].Mod, mod) || rows[index].Status != CollectionAppendStatus.Append)
                continue;
            rows[index] = rows[index] with { Status = CollectionAppendStatus.Conflict, Detail = reason };
            return;
        }
    }

    private void DrawRow(Rect rect, CollectionAppendRow<ModMetaData> row)
    {
        Widgets.DrawHighlightIfMouseover(rect);
        var status = StatusText(row.Status);
        Widgets.Label(new Rect(rect.x + 8, rect.y + 3, rect.width - 16, 20),
            $"{row.Member.Title}  ·  {status}");
        var detail = row.Detail;
        if (row.Status == CollectionAppendStatus.Append)
            detail = $"{row.CollectionTitle}  ·  {row.Mod.PackageIdPlayerFacing}";
        else if (!string.IsNullOrEmpty(detail))
            detail = $"{row.CollectionTitle}  ·  {detail}";
        else
            detail = row.CollectionTitle;
        Widgets.Label(new Rect(rect.x + 8, rect.y + 23, rect.width - 16, 20), detail);
    }

    private string PlanSummary()
    {
        if (plan == null)
            return resultStatus;
        var additions = plan.Rows.Count(row => row.Status == CollectionAppendStatus.Append);
        var skipped = plan.Rows.Count - additions;
        return $"{additions} safe addition(s) · {skipped} skipped or blocked · existing enabled order stays unchanged.";
    }

    private static string StatusText(CollectionAppendStatus status) => status switch
    {
        CollectionAppendStatus.NestedCollection => "Nested collection",
        CollectionAppendStatus.Unavailable => "Unavailable",
        CollectionAppendStatus.Ignored => "Ignored",
        CollectionAppendStatus.NotInstalled => "Not installed",
        CollectionAppendStatus.AlreadyEnabled => "Already enabled",
        CollectionAppendStatus.Duplicate => "Duplicate",
        CollectionAppendStatus.Append => "Will append",
        CollectionAppendStatus.Conflict => "Blocked · conflict",
        _ => "Skipped"
    };

    private void ConfirmAppend()
    {
        if (!ResolveSnapshots())
        {
            plan = null;
            return;
        }

        var currentSnapshots = snapshots.ToArray();
        var currentActive = ModsConfig.ActiveModsInLoadOrder.ToArray();
        var currentPlan = BuildPlan(currentSnapshots, currentActive);
        if (!SameReferences(previewSnapshots, currentSnapshots) || !SameReferences(previewActiveOrder, currentActive) ||
            previewIgnoreVersion != profile.IgnoreVersion || previewSubscriptionVersion != CollectionsIntegration.SubscriptionVersion ||
            !SameRows(plan?.Rows, currentPlan.Rows))
        {
            plan = currentPlan;
            previewSnapshots = currentSnapshots;
            previewActiveOrder = currentActive;
            previewIgnoreVersion = profile.IgnoreVersion;
            previewSubscriptionVersion = CollectionsIntegration.SubscriptionVersion;
            resultStatus = "The preview changed. Review the refreshed list and confirm again.";
            return;
        }

        var additions = currentPlan.Additions.ToArray();
        if (additions.Length == 0)
            return;
        var originalIds = currentActive.Select(mod => mod.PackageId).ToList();
        var expected = currentActive.ToList();
        foreach (var mod in additions)
        {
            CollectionsIntegration.Enable(page, mod);
            expected.Add(mod);
            if (!SameReferences(expected, ModsConfig.ActiveModsInLoadOrder.ToArray()))
            {
                ModsConfig.SetActiveToList(originalIds);
                resultStatus = $"No mods appended. The game’s load-order rules blocked {mod.Name}.";
                RefreshPlan(force: true);
                return;
            }
        }
        resultStatus = $"Appended {additions.Length} mod(s).";
        RefreshPlan(force: true);
    }

    private static bool SameRows(IReadOnlyList<CollectionAppendRow<ModMetaData>> left,
        IReadOnlyList<CollectionAppendRow<ModMetaData>> right)
    {
        if (left == null || right == null || left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            if (left[index].CollectionId != right[index].CollectionId || left[index].Member.Id != right[index].Member.Id ||
                left[index].Status != right[index].Status || left[index].Detail != right[index].Detail ||
                !ReferenceEquals(left[index].Mod, right[index].Mod))
                return false;
        }
        return true;
    }

    private static bool SameReferences<T>(IReadOnlyList<T> left, IReadOnlyList<T> right) where T : class
    {
        if (left == null || right == null || left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
            if (!ReferenceEquals(left[index], right[index]))
                return false;
        return true;
    }
}
