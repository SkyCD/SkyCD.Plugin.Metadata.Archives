using FsPath = SkyCD.IO.FileSystem.Path;
using FsStream = SkyCD.IO.FileSystem.Stream;
using SkyCD.IO.FileSystem.Exceptions;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using SkyCD.Plugin.Metadata.Archives.Import;
using SkyCD.SDK.Scanning.Indexing;
using SkyCD.Plugin.Metadata.Archives.Models;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using FsFile = SkyCD.IO.FileSystem.File;

namespace SkyCD.Plugin.Metadata.Archives.FileFormats.SevenZip.Import;

/// <summary>
/// Extracts 7z entries into a unique temporary directory with bounded resource usage and exposes each
/// extracted file as a host index work item. Disposing the returned set deletes the directory.
/// </summary>
internal static class SevenZipIndexWorkItems
{
    private const int CopyBufferBytes = 81_920;

    public static async Task<IndexWorkItemSet> CreateAsync(
        IndexWorkItemRequest request,
        ArchiveIndexLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        limits.Validate();

        var workspace = FsDirectory.CreateTempDirectory("skycd-sevenzip-index-");

        try
        {
            await using var source = await request.OpenSource(cancellationToken).ConfigureAwait(false);
            using var sourceWorkspace = source.CanSeek ? null : FsDirectory.CreateTempDirectory("skycd-sevenzip-buffer-");
            using var sourceLease = sourceWorkspace is null
                ? null
                : await FsFile.CopyToTempFileAsync(source, sourceWorkspace.GetFilePath(".skycd-sevenzip-source"), cancellationToken).ConfigureAwait(false);
            var bufferedSource = sourceLease?.Stream;
            using var archive = (SevenZipArchive)SevenZipArchive.OpenArchive(bufferedSource ?? source);

            var entries = archive.Entries.ToList();
            var items = new List<IndexWorkItem>();
            var budget = new ExtractionBudget();

            for (var index = 0; index < entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = await ExtractEntryAsync(entries[index], index + 1, workspace.Path, limits, budget,
                    cancellationToken).ConfigureAwait(false);
                if (item is not null)
                {
                    items.Add(item);
                }

                Report(request.Progress, index + 1, entries.Count);
            }

            Report(request.Progress, entries.Count, entries.Count);
            return new IndexWorkItemSet(items, () =>
            {
                workspace.Dispose();
                return ValueTask.CompletedTask;
            });
        }
        catch (OperationCanceledException)
        {
            workspace.Dispose();
            throw;
        }
        catch (Exception exception) when (IsArchiveFailure(exception))
        {
            workspace.Dispose();
            return IndexWorkItemSet.Empty;
        }
        catch (Exception)
        {
            workspace.Dispose();
            throw;
        }
    }

    private static async Task<IndexWorkItem?> ExtractEntryAsync(
        SevenZipArchiveEntry entry,
        int index,
        string tempRoot,
        ArchiveIndexLimits limits,
        ExtractionBudget budget,
        CancellationToken cancellationToken)
    {
        if (entry.IsDirectory || entry.IsEncrypted)
        {
            return null;
        }

        var modified = TryGetModified(entry);
        if (ArchiveEntryPath.NormalizeOrNull(entry.Key) is not (var normalized, var safe))
        {
            return null;
        }

        var length = TryGetLength(entry);
        if (index > limits.MaxEntries || !safe ||
            FsPath.ResolveUnderRootOrNull(tempRoot, normalized) is not { } fullPath)
        {
            return null;
        }

        if (!budget.TryReserve(length, limits))
        {
            return null;
        }

        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using var input = await entry.OpenEntryStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await FsStream.CopyBoundedAsync(input, output, limits.MaxEntryBytes, cancellationToken).ConfigureAwait(false);

            return new IndexWorkItem(normalized, length, token => OpenExtractedAsync(fullPath, token), modified);
        }
        catch (StreamCopyLimitExceededException)
        {
            budget.Release(length);
            return null;
        }
        catch (Exception exception) when (IsArchiveFailure(exception))
        {
            budget.Release(length);
            return null;
        }
    }

    private static Task<Stream> OpenExtractedAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    private static long TryGetLength(SevenZipArchiveEntry entry)
    {
        try
        {
            return Math.Max(0, entry.Size);
        }
        catch (Exception exception) when (IsArchiveFailure(exception))
        {
            return 0;
        }
    }

    private static DateTimeOffset? TryGetModified(SevenZipArchiveEntry entry)
    {
        try
        {
            return entry.LastModifiedTime is DateTime value
                ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
                : null;
        }
        catch (Exception exception) when (IsArchiveFailure(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// Encrypted headers, damaged data and unsupported compression methods surface as one of these
    /// exceptions; the archive is then treated as unindexable instead of failing the whole scan.
    /// </summary>
    private static bool IsArchiveFailure(Exception exception) =>
        exception is IOException or InvalidDataException or InvalidFormatException or ExtractionException
            or IncompleteArchiveException or NotSupportedException or ArgumentException or InvalidOperationException
            or SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException;

    private static void Report(IProgress<int>? progress, int completed, int total) =>
        progress?.Report(total <= 0 ? 100 : Math.Clamp(completed * 100 / total, 0, 100));

    private sealed class ExtractionBudget
    {
        private long totalBytes;

        public bool TryReserve(long bytes, ArchiveIndexLimits limits)
        {
            if (bytes < 0 || bytes > limits.MaxEntryBytes || totalBytes + bytes > limits.MaxTotalBytes)
            {
                return false;
            }

            totalBytes += bytes;
            return true;
        }

        public void Release(long bytes)
        {
            if (bytes > 0)
            {
                totalBytes -= bytes;
            }
        }
    }
}
