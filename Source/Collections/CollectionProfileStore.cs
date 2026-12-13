using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Collections;

internal static class CollectionProfileStore
{
    internal sealed record SavedSnapshot(string Title, WorkshopMember[] Members);

    internal sealed record SavedCollection(ulong Id, string Title, WorkshopMember[] Members,
        bool Unfollowed = false, SavedSnapshot Reviewed = null, IReadOnlyList<WorkshopMember> PendingRemovals = null)
    {
        internal WorkshopCollection Snapshot() => new(Id, Title, Members);
        internal WorkshopCollection ReviewedSnapshot() => new(Id, Reviewed.Title, Reviewed.Members);
    }

    internal static SavedCollection[] ReadCollections(string path) => ReadOrMigrate(path,
        xml => Root(xml, "Collections").Elements("Collection").Select(ReadCollection).ToArray(),
        json => JsonSerializer.Deserialize<SavedCollection[]>(json),
        saved => saved != null && saved.All(ValidCollection) &&
            saved.Select(entry => entry.Id).Distinct().Count() == saved.Length,
        SaveCollections);

    internal static HashSet<ulong> ReadIgnored(string path) => ReadOrMigrate(path, xml =>
    {
        var ids = new HashSet<ulong>();
        foreach (var item in Root(xml, "IgnoredMods").Elements("Mod"))
            if (!ids.Add(RequiredId(item)))
                throw new InvalidDataException("Duplicate ignored Workshop mod ID.");

        return ids;
    }, json =>
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Ids", out var ids))
            root = ids;

        return root.Deserialize<HashSet<ulong>>();
    }, ids => ids != null && !ids.Contains(0), SaveIgnored);

    internal static void SaveCollections(string path, IEnumerable<SavedCollection> entries) =>
        Save(path, new XElement("Collections", entries.Select(entry => new XElement("Collection",
            new XAttribute("id", entry.Id), entry.Unfollowed ? new XAttribute("unfollowed", true) : null,
            new XElement("Title", entry.Title), WriteMembers(entry.Members),
            entry.Reviewed == null ? null : new XElement("Reviewed", new XElement("Title", entry.Reviewed.Title),
                WriteMembers(entry.Reviewed.Members)),
            entry.PendingRemovals == null ? null : WriteMembers(entry.PendingRemovals, "PendingRemovals")))));

    internal static void SaveIgnored(string path, HashSet<ulong> ids) =>
        Save(path, new XElement("IgnoredMods", ids.Select(id => new XElement("Mod", new XAttribute("id", id)))));

    internal static bool IsReadFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or JsonException or
            FormatException or OverflowException;

    private static SavedCollection ReadCollection(XElement entry)
    {
        var reviewed = entry.Element("Reviewed");
        return new(RequiredId(entry), (string)entry.Element("Title"), ReadMembers(entry),
            (bool?)entry.Attribute("unfollowed") ?? false,
            reviewed == null ? null : new((string)reviewed.Element("Title"), ReadMembers(reviewed)),
            ReadMembers(entry, "PendingRemovals"));
    }

    private static WorkshopMember[] ReadMembers(XElement entry, string name = "Members") => entry.Element(name)?.Elements("Member")
        .Select(member => new WorkshopMember(RequiredId(member), (string)member.Element("Title"),
            (bool?)member.Attribute("collection") ?? false, (bool?)member.Attribute("available") ?? false)).ToArray();

    private static XElement WriteMembers(IEnumerable<WorkshopMember> members, string name = "Members") => new(name, members.Select(member =>
        new XElement("Member", new XAttribute("id", member.Id), new XAttribute("collection", member.IsCollection),
            new XAttribute("available", member.Available), new XElement("Title", member.Title))));

    private static ulong RequiredId(XElement element) => (ulong?)element.Attribute("id") ?? 0;

    private static bool ValidCollection(SavedCollection entry)
    {
        if (entry == null || entry.Id == 0)
            return false;

        HashSet<ulong> pending = null;
        if (entry.PendingRemovals != null)
        {
            if (entry.Unfollowed || entry.PendingRemovals.Count == 0)
                return false;

            pending = new(entry.PendingRemovals.Count);
            foreach (var member in entry.PendingRemovals)
                if (member?.Title == null || member.Id == 0 || member.IsCollection || !pending.Add(member.Id))
                    return false;
        }

        return ValidSnapshot(entry.Title, entry.Members, pending) &&
            (entry.Reviewed == null || ValidSnapshot(entry.Reviewed.Title, entry.Reviewed.Members, pending));
    }

    private static bool ValidSnapshot(string title, WorkshopMember[] members, HashSet<ulong> pending)
    {
        if (title == null || members == null)
            return false;

        var ids = new HashSet<ulong>(members.Length);
        foreach (var member in members)
            if (member?.Title == null || member.Id == 0 || !ids.Add(member.Id) ||
                !member.IsCollection && pending?.Contains(member.Id) == true)
                return false;

        return true;
    }

    private static XElement Root(Stream file, string name)
    {
        var root = XElement.Load(file, LoadOptions.PreserveWhitespace);
        return root.Name == name ? root : throw new InvalidDataException($"Expected {name} settings.");
    }

    private static T ReadOrMigrate<T>(string path, Func<Stream, T> readXml, Func<Stream, T> readLegacy,
        Func<T, bool> valid, Action<string, T> save)
    {
        FileStream xml;
        try
        {
            xml = File.OpenRead(path);
        }
        catch (FileNotFoundException)
        {
            T migrated;
            using (var json = File.OpenRead(Path.ChangeExtension(path, ".json")))
                migrated = readLegacy(json);
            if (!valid(migrated))
                throw new InvalidDataException("Invalid legacy Collection Manager data.");
            save(path, migrated);
            return migrated;
        }

        using (xml)
        {
            var saved = readXml(xml);
            return valid(saved) ? saved : throw new InvalidDataException("Invalid Collection Manager data.");
        }
    }

    private static void Save(string path, XElement document)
    {
        var temporary = path + ".tmp";
        using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings { Indent = true, NewLineHandling = NewLineHandling.Entitize }))
            document.Save(writer);
        File.Move(temporary, path, overwrite: true);
    }
}
