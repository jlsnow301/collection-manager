using System;
using System.Linq;
using RimWorld;
using Verse;

namespace Collections;

internal sealed class CollectionAuthorCatalog
{
    private readonly ModCollectionManifest[] recommendations;
    private readonly ILookup<ulong, (string SourceLabel, AuthorCollection Entry)> info;

    internal CollectionAuthorCatalog()
    {
        var manifests = ModLister.AllInstalledMods
            .Select(mod => ModCollectionManifest.Read(mod.RootDir.FullName, mod.Name, mod.PackageId))
            .Where(manifest => manifest != null).OrderBy(manifest => manifest.SourceLabel, StringComparer.OrdinalIgnoreCase).ToArray();
        recommendations = manifests.Where(manifest => manifest.Collections.Any(entry => entry.Recommend)).ToArray();
        info = manifests.SelectMany(manifest => manifest.Collections, (manifest, entry) => (manifest.SourceLabel, Entry: entry))
            .Where(provider => provider.Entry.Description != null || provider.Entry.BannerPath != null || provider.Entry.Links.Length != 0)
            .ToLookup(provider => provider.Entry.Id);
    }

    internal bool HasRecommendations => recommendations.Length != 0;
    internal bool HasInfo(ulong id) => info.Contains(id);
    internal string InfoTooltip(ulong id) => "Collection info provided by:\n" +
        string.Join("\n", info[id].Select(provider => provider.SourceLabel));

    internal void OpenRecommendations(Page_ModsConfig page, CollectionProfile profile, Action<ulong> select)
    {
        void Open(ModCollectionManifest manifest) => Find.WindowStack.Add(
            new CollectionRecommendationsDialog(page, profile, manifest, select));
        if (recommendations.Length == 1)
            Open(recommendations[0]);
        else
            Find.WindowStack.Add(new FloatMenu(recommendations.Select(manifest =>
                new FloatMenuOption(manifest.SourceLabel, () => Open(manifest))).ToList()));
    }

    internal void OpenInfo(ulong id)
    {
        var providers = info[id].ToArray();
        void Open((string SourceLabel, AuthorCollection Entry) provider) => Find.WindowStack.Add(
            new CollectionAuthorInfoDialog(provider.SourceLabel, provider.Entry));
        if (providers.Length == 1)
            Open(providers[0]);
        else
            Find.WindowStack.Add(new FloatMenu(providers.Select(provider =>
                new FloatMenuOption(provider.SourceLabel, () => Open(provider))).ToList()));
    }
}
