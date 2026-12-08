using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Archives;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Lha;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Lha.Tests;
using Xunit;
using SkyCD.Plugin.Metadata.Archives.Models;

namespace SkyCD.Plugin.Host.Tests;

public sealed class LhaArchiveIndexTests
{
    [Fact]
    public async Task GetWorkItemsAsync_ExtractsSafeEntries_AndSkipsUnsafePaths()
    {
        using var archive = LhaTestArchiveBuilder.CreateRawStored(
            ("safe.txt", "ok"),
            ("/absolute.txt", "evil"),
            ("C:/drive.txt", "evil"),
            ("..", "evil"),
            ("folder/nested.txt", "nested"));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(archive, "sample.lha"));

        var safe = set.Items.Single(item => item.Name == "safe.txt");
        Assert.Equal(2, safe.SizeBytes);

        var extracted = Assert.IsType<FileStream>(await safe.OpenSource(CancellationToken.None));
        var fullPath = extracted.Name;
        var tempRoot = Path.GetDirectoryName(fullPath)!;
        await using (extracted)
        {
            Assert.Equal("ok", await File.ReadAllTextAsync(fullPath));
            Assert.StartsWith(Path.GetTempPath(), tempRoot);
        }

        Assert.Contains(set.Items, item => item.Name == "folder/nested.txt");
        Assert.DoesNotContain(set.Items, item => item.Name.Contains("absolute", StringComparison.Ordinal));
        Assert.DoesNotContain(set.Items, item => item.Name.Contains("drive", StringComparison.Ordinal));
        Assert.DoesNotContain(set.Items, item => item.Name.Split('/').Any(part => part is "." or ".."));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "absolute.txt")));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "drive.txt")));

        await set.DisposeAsync();
        Assert.False(File.Exists(fullPath));
        Assert.False(Directory.Exists(tempRoot));
    }

    [Fact]
    public async Task GetWorkItemsAsync_CompressedEntry_ExtractsExpectedContent()
    {
        var content = new string('x', 8192);
        using var archive = LhaTestArchiveBuilder.CreateCompressed(("packed.txt", content));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(archive, "sample.lha"));

        try
        {
            var item = Assert.Single(set.Items);
            Assert.Equal("packed.txt", item.Name);
            Assert.Equal(content.Length, item.SizeBytes);

            await using var stream = await item.OpenSource(CancellationToken.None);
            using var reader = new StreamReader(stream);
            Assert.Equal(content, await reader.ReadToEndAsync());
        }
        finally
        {
            await set.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetWorkItemsAsync_DamagedArchive_ReturnsEmptySet()
    {
        using var broken = LhaTestArchiveBuilder.CreateDamaged();

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(broken, "broken.lha"));

        Assert.Empty(set.Items);
        await set.DisposeAsync();
    }

    [Fact]
    public async Task GetWorkItemsAsync_UnsupportedMethod_ReturnsEmptySet()
    {
        using var archive = LhaTestArchiveBuilder.CreateUnsupportedMethod(("stored.bin", "abc"));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(archive, "sample.lha"));

        Assert.Empty(set.Items);
        await set.DisposeAsync();
    }

    [Fact]
    public async Task GetWorkItemsAsync_EntryOverLimit_IsSkipped_WhileSafeEntryIsReturned()
    {
        using var archive = LhaTestArchiveBuilder.CreateStored(("small.txt", "ok"), ("large.txt", new string('x', 64)));
        var plugin = new ArchivesIndexPlugin(TestTemporaryFiles.Instance, new ArchiveIndexLimits(MaxEntries: 100, MaxEntryBytes: 8,
            MaxTotalBytes: 1024));

        var set = await plugin.GetWorkItemsAsync(RequestFor(archive, "sample.lha"));

        try
        {
            var item = Assert.Single(set.Items);
            Assert.Equal("small.txt", item.Name);
        }
        finally
        {
            await set.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetWorkItemsAsync_NonLhaSource_ReturnsEmptySet()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("plain text"));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(stream, "notes.txt"));

        Assert.Empty(set.Items);
        await set.DisposeAsync();
    }

    [Fact]
    public async Task GetWorkItemsAsync_Cancellation_Propagates()
    {
        using var archive = LhaTestArchiveBuilder.CreateStored(("a.txt", "a"), ("b.txt", "b"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(archive, "sample.lha"), cancellation.Token));
    }





    private static IndexWorkItemRequest RequestFor(Stream stream, string fileName) => new()
    {
        FileName = fileName,
        SizeBytes = stream.Length,
        OpenSource = _ => Task.FromResult<Stream>(new NonDisposingStream(stream))
    };

    /// <summary>Lets the plugin dispose its source stream while the test keeps ownership of the memory stream.</summary>
    private sealed class NonDisposingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class TestMetadataCapability : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor { get; } = new(
            Extensions: ["*"],
            ContentTypes: ["*"],
            Schema: new MediaMetadataSchema("test.schema", 1,
                [new MediaMetadataField("indexed", MediaMetadataType.Text)]),
            Priority: 0,
            IsOptIn: false);

        public Task<MediaExtractionResult> ExtractAsync(
            MediaItem item,
            IMediaSource source,
            IProgress<MediaProgress>? progress,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new MediaExtractionResult([
                new MediaMetadataValue("indexed", MediaMetadataType.Text, Text: "yes")
            ]));
        }
    }
}
