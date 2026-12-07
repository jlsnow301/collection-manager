using System;
using System.IO;
using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Collections.Tests;

[TestClass]
public sealed class ModCollectionManifestTests
{
    [TestMethod]
    public void MissingMalformedAndEmptyManifestsReturnNull()
    {
        using var directory = new ModDirectory();
        ModCollectionManifest.Read(directory.Path, "Example", "example.mod").Should().BeNull();

        directory.WriteManifest("{");
        ModCollectionManifest.Read(directory.Path, "Example", "example.mod").Should().BeNull();

        directory.WriteManifest("{\"collections\":[]}");
        ModCollectionManifest.Read(directory.Path, "Example", "example.mod").Should().BeNull();

        directory.WriteManifest("{\"collections\":[{}, {\"id\":\"0\"}, {\"id\":\"not-an-id\"}]}");
        ModCollectionManifest.Read(directory.Path, "Example", "example.mod").Should().BeNull();
    }

    [TestMethod]
    public void KeepsFirstValidIdAndAcceptsNumericIds()
    {
        using var directory = new ModDirectory();
        directory.WriteManifest("""
            {"collections":[
              {"id":"17","label":"First"},
              {"id":"17","label":"Duplicate"},
              {"id":18,"label":"Numeric"},
              {"id":0,"label":"Zero"},
              {"id":18446744073709551616}
            ]}
            """);

        var manifest = ModCollectionManifest.Read(directory.Path, "Publisher", "publisher.example");
        manifest.Should().NotBeNull();
        manifest.SourceLabel.Should().Be("publisher.example — Publisher");
        manifest.Collections.Should().HaveCount(2);
        manifest.Collections[0].Id.Should().Be(17);
        manifest.Collections[0].Label.Should().Be("First");
        manifest.Collections[0].Recommend.Should().BeFalse();
        manifest.Collections[0].Description.Should().BeNull();
        manifest.Collections[0].Links.Should().BeEmpty();
        manifest.Collections[1].Id.Should().Be(18);
        manifest.Collections[1].Label.Should().Be("Numeric");
    }

    [TestMethod]
    public void ReadsRecommendationMetadataAndOnlyKeepsSafeHttpsLinks()
    {
        using var directory = new ModDirectory();
        directory.WriteManifest("""
            {"collections":[
              {"id":"21","label":"  ","description":"  "},
              {"id":"22","label":"Featured","recommend":true,"description":"A useful list",
               "links":[
                 {"label":"Discord","url":"https://discord.example/community"},
                 {"label":"HTTP","url":"http://example.com"},
                 {"label":"Credentials","url":"https://user:pass@example.com"},
                 {"label":"Malformed","url":"https://"}]}
            ]}
            """);

        var collections = ModCollectionManifest.Read(directory.Path, "Mod Author", "author.example").Collections;
        collections.Should().HaveCount(2);
        collections[0].Id.Should().Be(21);
        collections[0].Label.Should().BeNull();
        collections[0].Recommend.Should().BeFalse();
        collections[0].Description.Should().BeNull();
        collections[0].Links.Should().BeEmpty();
        collections[1].Recommend.Should().BeTrue();
        collections[1].Description.Should().Be("A useful list");
        collections[1].Links.Should().ContainSingle();
        collections[1].Links[0].Label.Should().Be("Discord");
        collections[1].Links[0].Url.AbsoluteUri.Should().Be("https://discord.example/community");
    }

    [TestMethod]
    public void ManifestCannotChooseItsAttributionOrInjectFormattingIntoTheSourceLabel()
    {
        using var directory = new ModDirectory();
        directory.WriteManifest("""
            {"name":"Trusted Publisher","packageId":"trusted.publisher","collections":[{"id":42,"recommend":true}]}
            """);

        var manifest = ModCollectionManifest.Read(directory.Path, "<b>Example\n\u202eMod</b>", "example.mod");

        manifest.SourceLabel.Should().Be("example.mod — b Example Mod /b");
    }

    [TestMethod]
    public void ResolvesOnlyLocalPngBannersAndReadBannerValidatesHeader()
    {
        using var directory = new ModDirectory();
        var pngPath = System.IO.Path.Combine(directory.AboutPath, "banner.png");
        File.WriteAllBytes(pngPath, PngHeader(320, 80));
        var absolutePath = System.IO.Path.Combine(directory.RootPath, "outside.png");
        File.WriteAllBytes(absolutePath, PngHeader(1, 1));
        directory.WriteManifest($$"""
            {"collections":[
              {"id":"31","banner":"banner.png"},
              {"id":"32","banner":"../outside.png"},
              {"id":"33","banner":{{System.Text.Json.JsonSerializer.Serialize(absolutePath)}} },
              {"id":"34","banner":"banner.jpg"},
              {"id":"35","banner":"missing.png"}
            ]}
            """);

        var collections = ModCollectionManifest.Read(directory.Path, "Mod", "example.mod").Collections;
        collections[0].BannerPath.Should().Be(pngPath);
        collections[1].BannerPath.Should().BeNull();
        collections[2].BannerPath.Should().BeNull();
        collections[3].BannerPath.Should().BeNull();
        collections[4].BannerPath.Should().BeNull();
        ModCollectionManifest.ReadBanner(collections[0].BannerPath).Should().Equal(PngHeader(320, 80));
        var invalidSignature = PngHeader(320, 80);
        invalidSignature[0] = 0;
        File.WriteAllBytes(pngPath, invalidSignature);
        ModCollectionManifest.ReadBanner(pngPath).Should().BeNull();
        ModCollectionManifest.ReadBanner(collections[4].BannerPath).Should().BeNull();
        ModCollectionManifest.ReadBanner(absolutePath).Should().Equal(PngHeader(1, 1));
    }

    [TestMethod]
    public void RejectsBannerSymlinksThatEscapeAboutWhenSymlinksAreAvailable()
    {
        using var directory = new ModDirectory();
        var outside = Directory.CreateTempSubdirectory("manifest-outside-");
        try
        {
            File.WriteAllBytes(System.IO.Path.Combine(outside.FullName, "banner.png"), PngHeader(1, 1));
            try
            {
                Directory.CreateSymbolicLink(System.IO.Path.Combine(directory.AboutPath, "outside"), outside.FullName);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                return;
            }

            directory.WriteManifest("{\"collections\":[{\"id\":41,\"banner\":\"outside/banner.png\"}]}");
            ModCollectionManifest.Read(directory.Path, "Mod", "example.mod").Collections[0].BannerPath.Should().BeNull();
            ModCollectionManifest.ReadBanner(System.IO.Path.Combine(directory.AboutPath, "outside", "banner.png")).Should().BeNull();
        }
        finally
        {
            outside.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void RejectsPngHeadersWithUnreasonableDimensionsAndOversizedFiles()
    {
        using var directory = new ModDirectory();
        var dimensionsPath = System.IO.Path.Combine(directory.RootPath, "dimensions.png");
        File.WriteAllBytes(dimensionsPath, PngHeader(8192, 8192));
        ModCollectionManifest.ReadBanner(dimensionsPath).Should().BeNull();

        var oversizedPath = System.IO.Path.Combine(directory.RootPath, "large.png");
        using (var stream = File.Create(oversizedPath))
            stream.SetLength(8 * 1024 * 1024 + 1);
        ModCollectionManifest.ReadBanner(oversizedPath).Should().BeNull();
    }

    private static byte[] PngHeader(uint width, uint height)
    {
        byte[] bytes = [137, 80, 78, 71, 13, 10, 26, 10, .. new byte[25]];
        bytes[11] = 13;
        bytes[12] = (byte)'I';
        bytes[13] = (byte)'H';
        bytes[14] = (byte)'D';
        bytes[15] = (byte)'R';
        WriteBigEndian(bytes, 16, width);
        WriteBigEndian(bytes, 20, height);
        return bytes;
    }

    private static void WriteBigEndian(byte[] bytes, int offset, uint value)
    {
        bytes[offset] = (byte)(value >> 24);
        bytes[offset + 1] = (byte)(value >> 16);
        bytes[offset + 2] = (byte)(value >> 8);
        bytes[offset + 3] = (byte)value;
    }

    private sealed class ModDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("manifest-tests-");
        internal string RootPath => directory.FullName;
        internal string AboutPath => System.IO.Path.Combine(RootPath, "About");
        internal string Path => RootPath;

        internal ModDirectory() => Directory.CreateDirectory(AboutPath);

        internal void WriteManifest(string content) =>
            File.WriteAllText(System.IO.Path.Combine(AboutPath, "ModCollection.json"), content, new UTF8Encoding(false));

        public void Dispose() => directory.Delete(recursive: true);
    }
}
