using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace Collections;

internal sealed class CollectionActivation
{
    private readonly ModMetaData[] active = ModsConfig.ActiveModsInLoadOrder.ToArray();
    private readonly long installedVersion = CollectionsIntegration.InstalledVersion;
    private readonly List<ModMetaData> additions = [];
    private readonly List<string> retained = [];
    internal readonly List<string> Enable = [];
    internal readonly List<string> Disable = [];
    internal readonly List<string> AlreadyEnabled = [];
    internal readonly List<string> Kept = [];
    internal readonly List<string> Skipped = [];
    internal readonly List<string> Blocked = [];
    internal bool CanApply => Blocked.Count == 0 && (Enable.Count != 0 || Disable.Count != 0);

    internal CollectionActivation(WorkshopCollection collection, bool only, Func<ulong, bool> ignored)
    {
        var selected = new Dictionary<string, ModMetaData>(StringComparer.OrdinalIgnoreCase);
        var roots = new HashSet<ModMetaData>();
        var keep = new HashSet<ModMetaData>();
        foreach (var mod in active)
        {
            selected[mod.PackageIdNonUnique] = mod;
            if (!only || mod.Official || mod.PackageIdNonUnique is "shadowh4nd.collections" or "brrainz.harmony")
                keep.Add(mod);
        }

        foreach (var member in collection.Members)
        {
            if (member.IsCollection)
                continue;

            var installed = CollectionsIntegration.Installed(member.Id);
            var reason = ignored(member.Id) ? "ignored" : !member.Available ? "unavailable"
                : installed == null || !installed.enabled ? "not installed" : null;
            if (reason != null)
            {
                Skipped.Add($"{CollectionProvenance.ItemLabel(member.Title, member.Id)} — {reason}");
                if (installed?.Active == true)
                    keep.Add(installed);
                continue;
            }

            var mod = selected.GetValueOrDefault(installed.PackageIdNonUnique) ?? installed;
            selected[mod.PackageIdNonUnique] = mod;
            if (roots.Add(mod) && mod.Active)
                AlreadyEnabled.Add(Label(mod));
        }

        if (roots.Count == 0)
        {
            Blocked.Add("No eligible collection mods are installed.");
            return;
        }

        var visited = new HashSet<ModMetaData>();
        foreach (var root in roots)
            Include(root);
        if (only)
            foreach (var mod in active)
                if (keep.Contains(mod))
                    Include(mod);

        foreach (var mod in active)
        {
            if (!keep.Contains(mod))
                Disable.Add(Label(mod));
            else
            {
                retained.Add(mod.PackageId);
                if (only && !roots.Contains(mod))
                    Kept.Add(Label(mod));
            }
        }

        void Include(ModMetaData mod)
        {
            if (!visited.Add(mod))
                return;

            keep.Add(mod);
            foreach (var dependency in mod.Dependencies)
            {
                var required = Resolve(dependency, selected, ignored);
                if (required == null)
                {
                    Blocked.Add($"{Label(mod)} requires {dependency.packageId} (missing or ignored)");
                    continue;
                }
                selected[required.PackageIdNonUnique] = required;
                Include(required);
            }

            if (mod.Active)
                return;

            additions.Add(mod);
            Enable.Add(roots.Contains(mod) ? Label(mod) : $"{Label(mod)} — dependency");
        }
    }

    private static ModMetaData Resolve(ModDependency dependency, Dictionary<string, ModMetaData> selected, Func<ulong, bool> ignored)
    {
        var alternatives = dependency.alternativePackageIds;
        if (selected.TryGetValue(dependency.packageId, out var match))
            return match;
        if (alternatives != null)
            foreach (var id in alternatives)
                if (selected.TryGetValue(id, out match))
                    return match;

        var installed = Candidate(dependency.packageId);
        if (installed == null && alternatives != null)
            foreach (var id in alternatives)
                if (Candidate(id) is { } alternative)
                    return alternative;
        return installed;

        ModMetaData Candidate(string id)
        {
            var mod = ModLister.GetModWithIdentifier(id.ToLowerInvariant(), ignorePostfix: true);
            return mod?.enabled == true && !ignored(CollectionsIntegration.PublishedFileId(mod)) ? mod : null;
        }
    }

    private static string Label(ModMetaData mod) => $"{CollectionProvenance.InlineText(mod.Name)} ({mod.PackageId})";

    internal bool TryApply()
    {
        if (!CanApply || installedVersion != CollectionsIntegration.InstalledVersion || !active.SequenceEqual(ModsConfig.ActiveModsInLoadOrder))
            return false;

        if (Disable.Count != 0)
            ModsConfig.SetActiveToList(retained);
        foreach (var mod in additions)
            mod.Active = true;
        return true;
    }
}
