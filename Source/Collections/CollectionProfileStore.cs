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
        bool Unfollowed = false, SavedSnapshot Reviewed = null)
    {
        internal WorkshopCollection Snapshot() => new(Id, Title, Members);
        internal WorkshopCollection ReviewedSnapshot() => new(Id, Reviewed.Title, Reviewed.Members);
    }

    internal sealed record IgnoredSource(ulong Id, string Title);
    internal sealed record SavedIgnored(HashSet<ulong> Ids, Dictionary<ulong, IgnoredSource> Sources);

    internal static SavedCollection[] ReadCollections(string path) => ReadOrMigrate(path,
        xml => Root(xml, "Collections").Elements("Collection").Select(ReadCollection).ToArray(),
        json => JsonSerializer.Deserialize<SavedCollection[]>(json),
        saved => saved != null && saved.All(entry => entry != null && entry.Id != 0 && ValidSnapshot(entry.Title, entry.Members) &&
            (entry.Reviewed == null || ValidSnapshot(entry.Reviewed.Title, entry.Reviewed.Members))) &&
            saved.Select(entry => entry.Id).Distinct().Count() == saved.Length,
        SaveCollections);

    internal static SavedIgnored ReadIgnored(string path) => ReadOrMigrate(path, xml =>
    {
        var ids = new HashSet<ulong>();
        var sources = new Dictionary<ulong, IgnoredSource>();
        foreach (var item in Root(xml, "IgnoredMods").Elements("Mod"))
        {
            var id = RequiredId(item);
            if (!ids.Add(id))
                throw new InvalidDataException("Duplicate ignored Workshop mod ID.");
            if (item.Element("Source") is { } source)
                sources.Add(id, new(RequiredId(source), (string)source.Element("Title")));
        }
        return new SavedIgnored(ids, sources);
    }, json =>
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Array
            ? new(document.RootElement.Deserialize<HashSet<ulong>>(), new())
            : document.RootElement.Deserialize<SavedIgnored>();
    }, saved => saved?.Ids != null && saved.Sources != null && !saved.Ids.Contains(0) &&
        saved.Sources.All(entry => saved.Ids.Contains(entry.Key) && entry.Value is { Id: > 0, Title: not null }),
        (file, saved) => SaveIgnored(file, saved.Ids, saved.Sources));

    internal static void SaveCollections(string path, IEnumerable<SavedCollection> entries) =>
        Save(path, new XElement("Collections", entries.Select(entry => new XElement("Collection",
            new XAttribute("id", entry.Id), entry.Unfollowed ? new XAttribute("unfollowed", true) : null,
            new XElement("Title", entry.Title), WriteMembers(entry.Members),
            entry.Reviewed == null ? null : new XElement("Reviewed", new XElement("Title", entry.Reviewed.Title),
                WriteMembers(entry.Reviewed.Members))))));

    internal static void SaveIgnored(string path, HashSet<ulong> ids, Dictionary<ulong, IgnoredSource> sources) =>
        Save(path, new XElement("IgnoredMods", ids.Select(id => new XElement("Mod", new XAttribute("id", id),
            sources.TryGetValue(id, out var source)
                ? new XElement("Source", new XAttribute("id", source.Id), new XElement("Title", source.Title)) : null))));

    internal static bool IsReadFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or JsonException or
            FormatException or OverflowException;

    private static SavedCollection ReadCollection(XElement entry)
    {
        var reviewed = entry.Element("Reviewed");
        return new(RequiredId(entry), (string)entry.Element("Title"), ReadMembers(entry),
            (bool?)entry.Attribute("unfollowed") ?? false,
            reviewed == null ? null : new((string)reviewed.Element("Title"), ReadMembers(reviewed)));
    }

    private static WorkshopMember[] ReadMembers(XElement entry) => entry.Element("Members")?.Elements("Member")
        .Select(member => new WorkshopMember(RequiredId(member), (string)member.Element("Title"),
            (bool?)member.Attribute("collection") ?? false, (bool?)member.Attribute("available") ?? false)).ToArray();

    private static XElement WriteMembers(WorkshopMember[] members) => new("Members", members.Select(member =>
        new XElement("Member", new XAttribute("id", member.Id), new XAttribute("collection", member.IsCollection),
            new XAttribute("available", member.Available), new XElement("Title", member.Title))));

    private static ulong RequiredId(XElement element) => (ulong?)element.Attribute("id") ?? 0;

    private static bool ValidSnapshot(string title, WorkshopMember[] members) => title != null && members != null &&
        members.All(member => member?.Title != null && member.Id != 0);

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
