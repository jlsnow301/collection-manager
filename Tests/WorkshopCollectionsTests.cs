using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class WorkshopCollectionsTests
{
    [DataRow(" 3521297585 ")]
    [DataRow("https://steamcommunity.com/sharedfiles/filedetails/?id=3521297585&searchtext=mods")]
    [DataRow("https://www.steamcommunity.com/workshop/filedetails/?l=english&id=3521297585")]
    [TestMethod]
    public void AcceptsWorkshopIdentifiers(string input)
    {
        WorkshopCollections.TryParseId(input, out var id).Should().BeTrue();
        id.Should().Be(3521297585UL);
    }

    [DataRow("")]
    [DataRow("0")]
    [DataRow("18446744073709551616")]
    [DataRow("https://steamcommunity.com.example/sharedfiles/filedetails/?id=3521297585")]
    [DataRow("https://steamcommunity.com/sharedfiles/filedetails/?id=3521297585&%69d=3521319712")]
    [DataRow("https://steamcommunity.com/sharedfiles/browse/?id=3521297585")]
    [TestMethod]
    public void RejectsInvalidOrAmbiguousIdentifiers(string input)
    {
        WorkshopCollections.TryParseId(input, out _).Should().BeFalse();
    }

    private static readonly WorkshopMember AvailableMod = new(202, "Available mod", false, true);
    private static readonly WorkshopMember NestedCollection = new(203, "Nested collection", true, true);
    private static readonly WorkshopMember PreviouslyAvailableMod = new(201, "Previously available mod", false, true);
    private static readonly WorkshopMember UnavailableMod = new(201, "Workshop item 201", false, false);
    private static readonly WorkshopCollection Original = new(101, "Fixture collection",
        [PreviouslyAvailableMod, AvailableMod, NestedCollection]);

    [TestMethod]
    public async Task CompleteDetailsRetainUnavailableMemberInCollectionOrder()
    {
        using var handler = new WorkshopReplyHandler("details-complete.json");
        using var client = new HttpClient(handler);
        using var directory = new ProfileDirectory();
        Task<WorkshopCollection> request = null;
        var profile = new CollectionProfile(directory.Path, id => request = WorkshopCollections.Fetch(id, _ => { }, client));

        var reply = await request;
        profile.Update();

        handler.AssertRequests();
        reply.Id.Should().Be(Original.Id);
        reply.Title.Should().Be(Original.Title);
        reply.Members.Should().Equal(UnavailableMod, AvailableMod, NestedCollection);
        profile.Error(Original.Id).Should().BeNull();
        profile.Get(Original.Id).Members.Should().Equal(reply.Members);
        profile.Changes[Original.Id].Removed.Should().Be(0);
        profile.ReviewMods().Should().ContainSingle().Which.Subscription.Should().BeNull();
        new CollectionProfile(directory.Path, _ => request).Get(Original.Id).Members.Should().Equal(reply.Members);
    }

    [TestMethod]
    public async Task MissingDetailsReportErrorWithoutReplacingSavedSnapshot()
    {
        using var handler = new WorkshopReplyHandler("details-incomplete.json");
        using var client = new HttpClient(handler);
        using var directory = new ProfileDirectory();
        var savedBytes = File.ReadAllBytes(directory.Path);
        Task<WorkshopCollection> request = null;
        var profile = new CollectionProfile(directory.Path, id => request = WorkshopCollections.Fetch(id, _ => { }, client));
        var loaded = profile.Get(Original.Id);

        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => request);
        profile.Update();

        handler.AssertRequests();
        profile.Error(Original.Id).Should().Be("Steam returned incomplete Workshop details.");
        profile.IsChecking(Original.Id).Should().BeFalse();
        profile.Changes.Should().BeEmpty();
        profile.ReviewMods().Should().BeEmpty();
        profile.Get(Original.Id).Should().BeSameAs(loaded);
        File.ReadAllBytes(directory.Path).Should().Equal(savedBytes);

        var reloaded = new CollectionProfile(directory.Path, _ => request).Get(Original.Id);
        reloaded.Title.Should().Be(Original.Title);
        reloaded.Members.Should().Equal(Original.Members);
    }

    [TestMethod]
    public async Task InvalidXmlTitleKeepsTheLastSavedCollection()
    {
        using var handler = new WorkshopReplyHandler("details-invalid-title.json");
        using var client = new HttpClient(handler);
        using var directory = new ProfileDirectory();
        var saved = File.ReadAllBytes(directory.Path);
        Task<WorkshopCollection> request = null;
        var profile = new CollectionProfile(directory.Path, id => request = WorkshopCollections.Fetch(id, _ => { }, client));

        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => request);
        profile.Update();

        profile.Error(Original.Id).Should().Contain("title");
        profile.Get(Original.Id).Members.Should().Equal(Original.Members);
        File.ReadAllBytes(directory.Path).Should().Equal(saved);
    }

    [TestMethod]
    public async Task LargeCollectionsFetchDetailsInHundredItemBatches()
    {
        using var handler = new ManyDetailsReplyHandler(205);
        using var client = new HttpClient(handler);

        var collection = await WorkshopCollections.Fetch(101, _ => { }, client);

        handler.DetailBatchSizes.Should().Equal(100, 100, 6);
        collection.Members.Should().HaveCount(205);
        collection.Members[0].Id.Should().Be(1000UL);
        collection.Members[^1].Id.Should().Be(1204UL);
    }

    [TestMethod]
    public async Task OversizedCollectionIsRejectedBeforeFetchingItemDetails()
    {
        using var handler = new ManyDetailsReplyHandler(20_001);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExceptionAsync<InvalidDataException>(() => WorkshopCollections.Fetch(101, _ => { }, client));
        error.Message.Should().StartWith("Steam collection exceeds");
        handler.DetailBatchSizes.Should().BeEmpty();
    }

    [DataRow(true)]
    [DataRow(false)]
    [TestMethod]
    public async Task OversizedWorkshopResponseIsRejectedWithOrWithoutContentLength(bool hasContentLength)
    {
        using var handler = new OversizedReplyHandler(hasContentLength);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExceptionAsync<InvalidDataException>(() => WorkshopCollections.Fetch(101, _ => { }, client));
        error.Message.Should().Be("Steam returned too much Workshop data.");
    }

    [TestMethod]
    public void ConfirmationLabelKeepsWorkshopIdentityOnASinglePlainTextLine()
    {
        CollectionProvenance.ItemLabel("First\r\n<b>Second\u202E", 101).Should().Be("First b Second (Workshop 101)");
        CollectionProvenance.ItemLabel("\r\n\u202E", 202).Should().Be("Workshop item 202");
    }

    private sealed class OversizedReplyHandler(bool hasContentLength) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const int size = 8 * 1024 * 1024 + 1;
            HttpContent content = hasContentLength ? new ByteArrayContent([]) : new StreamContent(new LengthlessBody(new byte[size]));
            if (hasContentLength)
                content.Headers.ContentLength = size;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class LengthlessBody(byte[] body) : MemoryStream(body)
    {
        public override bool CanSeek => false;
    }

    private sealed class ManyDetailsReplyHandler(int memberCount) : HttpMessageHandler
    {
        internal readonly List<int> DetailBatchSizes = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var fields = (await request.Content.ReadAsStringAsync(cancellationToken)).Split('&').Select(WebUtility.UrlDecode).ToArray();
            byte[] body;
            if (request.RequestUri.AbsolutePath.EndsWith("GetCollectionDetails/v1/", StringComparison.Ordinal))
            {
                fields.Should().Contain("collectioncount=1").And.Contain("publishedfileids[0]=101");
                var children = Enumerable.Range(0, memberCount).Select(index => new
                {
                    publishedfileid = (1000 + index).ToString(),
                    sortorder = index,
                    filetype = 0
                });
                body = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    response = new
                    {
                        collectiondetails = new[]
                        {
                            new { publishedfileid = "101", result = 1, children }
                        }
                    }
                });
            }
            else
            {
                request.RequestUri.AbsolutePath.Should().EndWith("GetPublishedFileDetails/v1/");
                var ids = fields.Where(field => field.StartsWith("publishedfileids[", StringComparison.Ordinal))
                    .Select(field => ulong.Parse(field[(field.IndexOf('=') + 1)..])).ToArray();
                fields.Should().Contain($"itemcount={ids.Length}");
                DetailBatchSizes.Add(ids.Length);
                body = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    response = new
                    {
                        publishedfiledetails = ids.Select(id => new
                        {
                            publishedfileid = id.ToString(),
                            result = 1,
                            consumer_app_id = 294100,
                            visibility = 0,
                            banned = 0,
                            title = $"Item {id}"
                        })
                    }
                });
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }
    }

    private sealed class ProfileDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("workshop-tests-");
        internal string Path { get; }

        internal ProfileDirectory()
        {
            Path = System.IO.Path.Combine(directory.FullName, "Collections.xml");
            var profile = new CollectionProfile(Path, _ => Task.FromResult(Original));
            profile.Follow(Original.Id);
            profile.Update();
        }

        public void Dispose() => directory.Delete(recursive: true);
    }

    private sealed class WorkshopReplyHandler(string detailsFixture) : HttpMessageHandler
    {
        private readonly List<string> operations = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri.Host.Should().Be("api.steampowered.com");
            request.RequestUri.Scheme.Should().Be("https");
            request.Content.Headers.ContentType.MediaType.Should().Be("application/x-www-form-urlencoded");
            var fields = (await request.Content.ReadAsStringAsync(cancellationToken)).Split('&').Select(WebUtility.UrlDecode);
            var operation = request.RequestUri.PathAndQuery;
            operations.Add(operation);
            var fixture = operation switch
            {
                "/ISteamRemoteStorage/GetCollectionDetails/v1/" => "collection.json",
                "/ISteamRemoteStorage/GetPublishedFileDetails/v1/" => detailsFixture,
                _ => throw new AssertFailedException($"Unexpected Workshop operation: {operation}")
            };
            if (fixture == "collection.json")
                fields.Should().BeEquivalentTo("collectioncount=1", "publishedfileids[0]=101");
            else
                fields.Should().BeEquivalentTo("itemcount=4", "publishedfileids[0]=101", "publishedfileids[1]=201",
                    "publishedfileids[2]=202", "publishedfileids[3]=203");

            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Workshop", fixture));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }

        internal void AssertRequests() => operations.Should().Equal(
            "/ISteamRemoteStorage/GetCollectionDetails/v1/", "/ISteamRemoteStorage/GetPublishedFileDetails/v1/");
    }
}
