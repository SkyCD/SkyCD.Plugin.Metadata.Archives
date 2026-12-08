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
using SkyCD.Plugin.Metadata.Archives.FileFormats.SevenZip;
using Xunit;
using SkyCD.Plugin.Metadata.Archives.Models;

namespace SkyCD.Plugin.Host.Tests;

public sealed class SevenZipIndexWorkItemTests
{
    private static string SampleArchivePath =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "7z", "sample.7z");

    [Fact]
    public async Task GetWorkItemsAsync_ExtractsArchiveFiles_AndCleansUpOnDispose()
    {
        await using var source = File.OpenRead(SampleArchivePath);
        var request = RequestFor(source, "sample.7z");

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(request);

        try
        {
            var item = Assert.Single(set.Items);
            Assert.Equal("root/deep/įrašas.txt", item.Name);
            Assert.True(item.SizeBytes > 0);

            var extracted = Assert.IsType<FileStream>(await item.OpenSource(CancellationToken.None));
            var fullPath = extracted.Name;
            await using (extracted)
            {
                Assert.True(await File.ReadAllTextAsync(fullPath) is { Length: > 0 });
            }

            await set.DisposeAsync();
            Assert.False(File.Exists(fullPath));
            Assert.False(Directory.Exists(Path.GetDirectoryName(fullPath)));
        }
        finally
        {
            await set.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetWorkItemsAsync_EntryOverLimit_IsSkipped()
    {
        await using var source = File.OpenRead(SampleArchivePath);
        var plugin = new ArchivesIndexPlugin(TestTemporaryFiles.Instance,
            new ArchiveIndexLimits(MaxEntries: 100, MaxEntryBytes: 1, MaxTotalBytes: 1024));

        var set = await plugin.GetWorkItemsAsync(RequestFor(source, "sample.7z"));

        try
        {
            Assert.Empty(set.Items);
        }
        finally
        {
            await set.DisposeAsync();
        }
    }

    [Fact]
    public async Task GetWorkItemsAsync_DamagedArchive_ReturnsEmptySet()
    {
        using var broken = new MemoryStream(Encoding.UTF8.GetBytes("not a 7z archive"));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(broken, "broken.7z"));

        Assert.Empty(set.Items);
        await set.DisposeAsync();
    }

    [Fact]
    public async Task GetWorkItemsAsync_NonSevenZipSource_ReturnsEmptySet()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("plain text"));

        var set = await new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(stream, "notes.txt"));

        Assert.Empty(set.Items);
        await set.DisposeAsync();
    }

    [Fact]
    public async Task GetWorkItemsAsync_Cancellation_Propagates()
    {
        await using var source = File.OpenRead(SampleArchivePath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ArchivesIndexPlugin(TestTemporaryFiles.Instance).GetWorkItemsAsync(RequestFor(source, "sample.7z"),
                cancellation.Token));
    }





    private static IndexWorkItemRequest RequestFor(Stream stream, string fileName) => new()
    {
        FileName = fileName,
        SizeBytes = stream.Length,
        OpenSource = _ => Task.FromResult<Stream>(new NonDisposingStream(stream))
    };

    /// <summary>Lets the plugin dispose its source stream while the test keeps ownership of the stream.</summary>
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
