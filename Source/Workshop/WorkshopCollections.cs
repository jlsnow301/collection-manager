using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Collections;

internal sealed record WorkshopMember(ulong Id, string Title, bool IsCollection, bool Available);
internal sealed record WorkshopCollection(ulong Id, string Title, WorkshopMember[] Members);

internal static class WorkshopCollections
{
    private const string Api = "https://api.steampowered.com/ISteamRemoteStorage/";
    private const int RimWorldApp = 294100;
    private const int DetailBatchSize = 100;
    private const int MaxCollectionMembers = 20000;
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private const int DetailBatchTimeoutSeconds = 20;
    private const int MaxDetailTimeoutSeconds = 120;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static bool TryNumber(string text, out ulong id) =>
        ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0;

    internal static bool TryParseId(string input, out ulong id)
    {
        input = input.Trim();
        if (TryNumber(input, out id))
            return true;

        if (!Uri.TryCreate(input, UriKind.Absolute, out var url) ||
            url.Scheme is not ("https" or "http") ||
            url.Host is not ("steamcommunity.com" or "www.steamcommunity.com") ||
            !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            url.AbsolutePath.TrimEnd('/') is not ("/sharedfiles/filedetails" or "/workshop/filedetails"))
            return false;

        var found = false;

        foreach (var entry in url.Query.TrimStart('?').Split('&'))
        {
            var separator = entry.IndexOf('=');
            if (separator < 0 || Uri.UnescapeDataString(entry[..separator]) != "id")
                continue;

            if (found || !TryNumber(Uri.UnescapeDataString(entry[(separator + 1)..]), out id))
                return false;

            found = true;
        }

        return found;
    }

    internal static Task<WorkshopCollection> Fetch(ulong id, Action<string> reportProgress) =>
        Fetch(id, reportProgress, Client);

    internal static async Task<WorkshopCollection> Fetch(ulong id, Action<string> reportProgress, HttpClient client)
    {
        using var collectionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(DetailBatchTimeoutSeconds));
        using var collection = await Post(client, "GetCollectionDetails", "collectioncount", [id], collectionTimeout.Token).ConfigureAwait(false);
        var roots = Rows(collection, "collectiondetails");
        if (roots.GetArrayLength() != 1 || ReadId(roots[0]) != id)
            throw new InvalidDataException("Steam did not return the requested collection.");

        var root = roots[0];
        if (root.GetProperty("result").GetInt32() != 1)
            throw new InvalidDataException("Not an accessible Workshop collection.");

        var children = new List<(ulong Id, int Order, bool IsCollection)>();
        if (root.TryGetProperty("children", out var rows))
        {
            if (rows.GetArrayLength() > MaxCollectionMembers)
                throw new InvalidDataException($"Steam collection exceeds {MaxCollectionMembers:N0} items.");

            foreach (var row in rows.EnumerateArray())
            {
                var child = ReadId(row);
                if (child != id)
                    children.Add((child, row.GetProperty("sortorder").GetInt32(), row.GetProperty("filetype").GetInt32() == 2));
            }
        }

        var ordered = children.OrderBy(child => child.Order).DistinctBy(child => child.Id).ToArray();
        var batchCount = (ordered.Length + 1 + DetailBatchSize - 1) / DetailBatchSize;
        var timeoutSeconds = Math.Min(MaxDetailTimeoutSeconds, DetailBatchTimeoutSeconds * batchCount);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var details = new Dictionary<ulong, (string Title, bool Available)>();

        foreach (var batch in ordered.Select(child => child.Id).Prepend(id).Chunk(DetailBatchSize))
        {
            reportProgress($"Loading Workshop details ({details.Count} / {ordered.Length + 1})…");
            using var response = await Post(client, "GetPublishedFileDetails", "itemcount", batch, timeout.Token).ConfigureAwait(false);

            foreach (var row in Rows(response, "publishedfiledetails").EnumerateArray())
            {
                var returnedId = ReadId(row);
                var available = row.GetProperty("result").GetInt32() == 1 &&
                    IsNumber(row, "consumer_app_id", RimWorldApp) &&
                    (IsNumber(row, "visibility", 0) || IsNumber(row, "visibility", 3)) && IsNumber(row, "banned", 0);
                var title = row.TryGetProperty("title", out var value) ? value.GetString() : null;
                if (title != null)
                {
                    try
                    {
                        XmlConvert.VerifyXmlChars(title);
                    }
                    catch (XmlException error)
                    {
                        throw new InvalidDataException("Steam returned a title that cannot be saved in XML.", error);
                    }
                }
                if (!batch.Contains(returnedId) || !details.TryAdd(returnedId, (title ?? $"Workshop item {returnedId}", available)))
                    throw new InvalidDataException("Steam returned unexpected Workshop details.");
            }
        }

        if (details.Count != ordered.Length + 1)
            throw new InvalidDataException("Steam returned incomplete Workshop details.");

        if (!details[id].Available)
            throw new InvalidDataException("This is not a public RimWorld Workshop collection.");

        var members = new WorkshopMember[ordered.Length];

        for (var i = 0; i < members.Length; i++)
        {
            var child = ordered[i];
            var detail = details[child.Id];
            members[i] = new WorkshopMember(child.Id, detail.Title, child.IsCollection, detail.Available);
        }

        return new WorkshopCollection(id, details[id].Title, members);
    }

    private static async Task<JsonDocument> Post(HttpClient client, string method, string count, ulong[] ids, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api}{method}/v1/");
        request.Content = new FormUrlEncodedContent(ids.Select((id, index) =>
            KeyValuePair.Create($"publishedfileids[{index}]", id.ToString(CultureInfo.InvariantCulture)))
            .Prepend(KeyValuePair.Create(count, ids.Length.ToString(CultureInfo.InvariantCulture))));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        const string sizeError = "Steam returned too much Workshop data.";
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
            throw new InvalidDataException(sizeError);
        try
        {
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, token).ConfigureAwait(false);
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new InvalidDataException(sizeError, error);
        }

        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);

        return await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
    }

    private static JsonElement Rows(JsonDocument document, string name) =>
        document.RootElement.GetProperty("response").GetProperty(name);

    private static ulong ReadId(JsonElement row) => TryNumber(row.GetProperty("publishedfileid").GetString(), out var id)
        ? id : throw new InvalidDataException("Steam returned an invalid Workshop ID.");

    private static bool IsNumber(JsonElement row, string name, int expected) =>
        row.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) && number == expected;
}
