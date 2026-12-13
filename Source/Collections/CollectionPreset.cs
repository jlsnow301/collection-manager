using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace Collections;

internal static class CollectionPreset
{
    internal const string FileName = "Mod_shadowh4nd.collections_CollectionPreset.xml";

    internal static IReadOnlyList<ulong> Read(string path)
    {
        using var file = File.OpenRead(path);
        var root = XElement.Load(file);
        if (root.Name != "CollectionPreset" || root.Element("collectionIds") is not { HasElements: false } ids)
            throw new InvalidDataException("Expected CollectionPreset with a collectionIds text field.");

        var result = new List<ulong>();
        foreach (var text in ids.Value.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries))
        {
            if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
                throw new InvalidDataException($"Invalid Steam Workshop collection ID: {text}.");
            result.Add(id);
        }
        return result;
    }
}
