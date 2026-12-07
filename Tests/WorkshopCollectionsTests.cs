using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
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
        profile.TakeAnnouncements().Should().Be(0);
        profile.Get(Original.Id).Should().BeSameAs(loaded);
        File.ReadAllBytes(directory.Path).Should().Equal(savedBytes);

        var reloaded = new CollectionProfile(directory.Path, _ => request).Get(Original.Id);
        reloaded.Title.Should().Be(Original.Title);
        reloaded.Members.Should().Equal(Original.Members);
    }

    private sealed class ProfileDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("workshop-tests-");
        internal string Path { get; }

        internal ProfileDirectory()
        {
            Path = System.IO.Path.Combine(directory.FullName, "Collections.json");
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
