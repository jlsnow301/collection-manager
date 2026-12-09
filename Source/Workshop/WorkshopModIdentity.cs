using System;
using System.Collections.Generic;
using System.IO;
using Verse;
using Verse.Steam;

namespace Collections;

internal sealed class WorkshopModIdentity
{
    private Dictionary<ModMetaData, ulong> modIds = new(ReferenceEqualityComparer.Instance);

    internal void Rebuild(
        IEnumerable<WorkshopItem> workshopItems,
        IEnumerable<ModMetaData> mods,
        Dictionary<ulong, ModMetaData> installed)
    {
        var idsByDirectory = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var ambiguousDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in workshopItems)
        {
            var id = (ulong)item.PublishedFileId;
            if (id == 0 || item.Directory == null)
                continue;

            var directory = Normalize(item.Directory.FullName);
            if (ambiguousDirectories.Contains(directory))
                continue;

            if (idsByDirectory.TryGetValue(directory, out var existing) && existing != id)
            {
                idsByDirectory.Remove(directory);
                ambiguousDirectories.Add(directory);
            }
            else
            {
                idsByDirectory[directory] = id;
            }
        }

        var currentModIds = new Dictionary<ModMetaData, ulong>(ReferenceEqualityComparer.Instance);
        installed.Clear();

        foreach (var mod in mods)
        {
            var id = mod.Source == ContentSource.SteamWorkshop
                ? FindInstalledId(mod.RootDir.FullName, idsByDirectory)
                : (ulong)mod.GetPublishedFileId();
            currentModIds[mod] = id;
            if (id != 0 && (!installed.TryGetValue(id, out var match) || (!match.Active && mod.Active)))
                installed[id] = mod;
        }

        modIds = currentModIds;
    }

    internal ulong PublishedFileId(ModMetaData mod)
    {
        if (mod == null)
            return 0;

        if (modIds.TryGetValue(mod, out var id))
            return id;

        return mod.Source == ContentSource.SteamWorkshop ? 0 : (ulong)mod.GetPublishedFileId();
    }

    private static ulong FindInstalledId(string directory, Dictionary<string, ulong> idsByDirectory)
    {
        return idsByDirectory.TryGetValue(Normalize(directory), out var id) ? id : 0;
    }

    private static string Normalize(string directory)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }
}
