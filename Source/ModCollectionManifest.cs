using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Collections;

internal sealed record ModCollectionManifest(string SourceLabel, AuthorCollection[] Collections)
{
    private const int MaxManifestBytes = 256 * 1024;
    private const int MaxCollections = 256;
    private const int MaxLinksPerCollection = 16;
    private const int MaxNameLength = 256;
    private const int MaxDescriptionLength = 4096;
    private const int MaxBannerPathLength = 512;
    private const int MaxUrlLength = 2048;
    private const int MaxBannerBytes = 8 * 1024 * 1024;
    private const int MaxBannerDimension = 8192;
    private const long MaxBannerPixels = 16 * 1024 * 1024;
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    internal static ModCollectionManifest Read(string modRoot, string modName, string packageId)
    {
        if (string.IsNullOrWhiteSpace(modRoot))
            return null;

        try
        {
            var root = Path.GetFullPath(modRoot);
            if (!Directory.Exists(root))
                return null;

            var about = Path.GetFullPath(Path.Combine(root, "About"));
            if (!IsWithin(root, about) || !Directory.Exists(about))
                return null;

            if (HasReparsePoint(root, about))
                return null;

            var manifestPath = Path.Combine(about, "ModCollection.json");
            if (!File.Exists(manifestPath) || HasReparsePoint(root, manifestPath))
                return null;

            var bytes = ReadBoundedFile(manifestPath, MaxManifestBytes);
            if (bytes == null)
                return null;

            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var rootElement = document.RootElement;
            if (rootElement.ValueKind != JsonValueKind.Object ||
                !rootElement.TryGetProperty("collections", out var entries) ||
                entries.ValueKind != JsonValueKind.Array)
                return null;

            var collections = new List<AuthorCollection>();
            var seen = new HashSet<ulong>();
            var index = 0;
            foreach (var entry in entries.EnumerateArray())
            {
                if (index++ == MaxCollections)
                    break;
                if (!TryReadId(entry, out var id) || !seen.Add(id))
                    continue;

                var label = ReadOptionalString(entry, "label", MaxNameLength);
                var description = ReadOptionalString(entry, "description", MaxDescriptionLength);
                var recommend = entry.TryGetProperty("recommend", out var recommendation) &&
                    recommendation.ValueKind is JsonValueKind.True;
                var bannerPath = ReadBannerPath(entry, root, about);
                var links = ReadLinks(entry);
                collections.Add(new AuthorCollection(id, label, recommend, description, bannerPath, links));
            }

            if (collections.Count == 0)
                return null;
            var idLabel = CollectionProvenance.InlineText(packageId);
            var nameLabel = CollectionProvenance.InlineText(modName ?? string.Empty);
            return new ModCollectionManifest(nameLabel.Length == 0 ? idLabel : $"{idLabel} — {nameLabel}", collections.ToArray());
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    internal static byte[] ReadBanner(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            if (HasReparsePoint(path))
                return null;
            var bytes = ReadBoundedFile(path, MaxBannerBytes);
            return IsValidPngHeader(bytes) ? bytes : null;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    private static byte[] ReadBoundedFile(string path, int maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 1 || stream.Length > maxBytes)
            return null;

        var bytes = new byte[(int)stream.Length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read == 0)
                return null;
            offset += read;
        }

        return stream.ReadByte() == -1 ? bytes : null;
    }

    private static bool IsValidPngHeader(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 33)
            return false;
        for (var index = 0; index < PngSignature.Length; index++)
            if (bytes[index] != PngSignature[index])
                return false;

        if (ReadBigEndianUInt32(bytes, 8) != 13 ||
            bytes[12] != (byte)'I' || bytes[13] != (byte)'H' ||
            bytes[14] != (byte)'D' || bytes[15] != (byte)'R')
            return false;

        var width = ReadBigEndianUInt32(bytes, 16);
        var height = ReadBigEndianUInt32(bytes, 20);
        return width is > 0 and <= MaxBannerDimension &&
            height is > 0 and <= MaxBannerDimension &&
            (long)width * height <= MaxBannerPixels;
    }

    private static uint ReadBigEndianUInt32(byte[] bytes, int offset) =>
        ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
        ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

    private static bool TryReadId(JsonElement entry, out ulong id)
    {
        id = 0;
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var value))
            return false;

        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetUInt64(out id) && id != 0;

        if (value.ValueKind != JsonValueKind.String)
            return false;

        var text = value.GetString();
        return text != null && text.Length is > 0 and <= 20 &&
            ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0;
    }

    private static string ReadOptionalString(JsonElement entry, string property, int maxLength)
    {
        if (!entry.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            return null;

        var text = value.GetString();
        return text != null && text.Length <= maxLength && !string.IsNullOrWhiteSpace(text) ? text : null;
    }

    private static AuthorCollectionLink[] ReadLinks(JsonElement entry)
    {
        if (!entry.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array)
            return [];

        var result = new List<AuthorCollectionLink>();
        var index = 0;
        foreach (var link in links.EnumerateArray())
        {
            if (index++ == MaxLinksPerCollection)
                break;
            if (link.ValueKind != JsonValueKind.Object)
                continue;

            var label = ReadOptionalString(link, "label", MaxNameLength);
            var urlText = ReadOptionalString(link, "url", MaxUrlLength);
            if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(urlText) ||
                !Uri.TryCreate(urlText, UriKind.Absolute, out var url) ||
                !url.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(url.Host) || url.UserInfo.Length != 0 || !url.IsWellFormedOriginalString())
                continue;

            result.Add(new AuthorCollectionLink(label, url));
        }

        return result.ToArray();
    }

    private static string ReadBannerPath(JsonElement entry, string root, string about)
    {
        try
        {
            return ReadBannerPathCore(entry, root, about);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    private static string ReadBannerPathCore(JsonElement entry, string root, string about)
    {
        var relative = ReadOptionalString(entry, "banner", MaxBannerPathLength);
        if (relative == null || Path.IsPathRooted(relative) || relative.Contains(':'))
            return null;

        var segments = relative.Replace('\\', '/').Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
            return null;

        var platformRelative = Path.Combine(segments);
        if (!Path.GetExtension(platformRelative).Equals(".png", StringComparison.OrdinalIgnoreCase))
            return null;

        var candidate = Path.GetFullPath(Path.Combine(about, platformRelative));
        return IsWithin(root, about) && IsWithin(about, candidate) &&
            !HasReparsePoint(root, candidate) && File.Exists(candidate)
                ? candidate
                : null;
    }

    private static bool HasReparsePoint(string parent, string path)
    {
        var fullParent = Path.GetFullPath(parent);
        var fullPath = Path.GetFullPath(path);
        if (!IsWithin(fullParent, fullPath))
            return true;
        return HasReparsePointBelow(fullParent, fullPath);
    }

    private static bool HasReparsePoint(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return HasReparsePointBelow(Path.GetPathRoot(fullPath), fullPath);
    }

    private static bool HasReparsePointBelow(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        if (relative == ".")
            return false;
        if (relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, PathComparison) ||
            relative.StartsWith(".." + Path.AltDirectorySeparatorChar, PathComparison) ||
            Path.IsPathRooted(relative))
            return true;

        var current = parent;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
                return true;
        }

        return false;
    }

    private static bool IsWithin(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        return relative != "." && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, PathComparison) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, PathComparison) &&
            !Path.IsPathRooted(relative);
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static bool IsReadFailure(Exception exception) => exception is
        IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
        System.Security.SecurityException or JsonException or OverflowException;
}

internal sealed record AuthorCollection(ulong Id, string Label, bool Recommend, string Description,
    string BannerPath, AuthorCollectionLink[] Links);
internal sealed record AuthorCollectionLink(string Label, Uri Url);
