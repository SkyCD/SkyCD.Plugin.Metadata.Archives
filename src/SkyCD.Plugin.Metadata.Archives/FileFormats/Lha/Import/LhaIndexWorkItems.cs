using FsPath = SkyCD.IO.FileSystem.Path;
using FsStream = SkyCD.IO.FileSystem.Stream;
using SkyCD.IO.FileSystem.Exceptions;
using Hst.Compression.Lha;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;
using SkyCD.Plugin.Metadata.Archives.Import;
using SkyCD.SDK.Scanning.Indexing;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Lha.Parsing;
using SkyCD.Plugin.Metadata.Archives.Models;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using FsFile = SkyCD.IO.FileSystem.File;

namespace SkyCD.Plugin.Metadata.Archives.FileFormats.Lha.Import;

/// <summary>
/// Extracts LHA entries into a unique temporary directory with bounded resource usage and exposes each
/// extracted file as a host index work item. Disposing the returned set deletes the directory.
/// </summary>
internal static class LhaIndexWorkItems
{
    private const int CopyBufferBytes = 81_920;

    public static async Task<IndexWorkItemSet> CreateAsync(
        IndexWorkItemRequest request,
        ArchiveIndexLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        limits.Validate();

        var workspace = FsDirectory.CreateTempDirectory("skycd-lha-index-");

        try
        {
            await using var source = await request.OpenSource(cancellationToken).ConfigureAwait(false);
            using var sourceWorkspace = source.CanSeek ? null : FsDirectory.CreateTempDirectory("skycd-lha-buffer-");
            using var sourceLease = sourceWorkspace is null
                ? null
                : await FsFile.CopyToTempFileAsync(source, sourceWorkspace.GetFilePath(".skycd-lha-source"), cancellationToken).ConfigureAwait(false);
            var bufferedSource = sourceLease?.Stream;
            var archiveStream = bufferedSource ?? source;

            if (!LhaArchiveSignature.Matches(archiveStream))
            {
                workspace.Dispose();
                return IndexWorkItemSet.Empty;
            }

            using var archive = new LhaArchive(archiveStream, LhaOptions.Default, leaveOpen: true);
            var items = await ExtractEntriesAsync(archive, workspace.Path, limits, request.Progress, cancellationToken)
                .ConfigureAwait(false);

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

    private static async Task<List<IndexWorkItem>> ExtractEntriesAsync(
        LhaArchive archive,
        string tempRoot,
        ArchiveIndexLimits limits,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var items = new List<IndexWorkItem>();
        var budget = new ExtractionBudget();
        var index = 0;

        var entries = await archive.EntriesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;

            if (IsDirectory(entry) || !string.IsNullOrEmpty(entry.LinkTarget))
            {
                continue;
            }

            if (ArchiveEntryPath.NormalizeOrNull(entry.Name) is not (var normalized, var safe)
                || !safe
                || FsPath.ResolveUnderRootOrNull(tempRoot, normalized) is not { } fullPath)
            {
                continue;
            }

            var length = Math.Max(entry.UnpackedSize, 0);
            if (index > limits.MaxEntries || !budget.TryReserve(length, limits))
            {
                continue;
            }

            var item = await ExtractEntryAsync(archive, entry, normalized, length, fullPath, limits, budget,
                cancellationToken).ConfigureAwait(false);
            if (item is not null)
            {
                items.Add(item);
            }
        }

        progress?.Report(100);
        return items;
    }

    private static async Task<IndexWorkItem?> ExtractEntryAsync(
        LhaArchive archive,
        LhaEntry entry,
        string normalized,
        long length,
        string fullPath,
        ArchiveIndexLimits limits,
        ExtractionBudget budget,
        CancellationToken cancellationToken)
    {
        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using var input = await archive.OpenEntryAsync(entry, cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await FsStream.CopyBoundedAsync(input, output, limits.MaxEntryBytes, cancellationToken).ConfigureAwait(false);

            return new IndexWorkItem(normalized, length, token => OpenExtractedAsync(fullPath, token),
                TryGetModified(entry));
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

    private static bool IsDirectory(LhaEntry entry)
    {
        var name = entry.Name ?? string.Empty;
        if (name.EndsWith('/') || name.EndsWith('\\'))
        {
            return true;
        }

        return string.Equals(entry.Method, LhaMethod.Lhd, StringComparison.Ordinal)
               && string.IsNullOrEmpty(entry.LinkTarget);
    }

    private static DateTimeOffset? TryGetModified(LhaEntry entry)
    {
        try
        {
            return new DateTimeOffset(DateTime.SpecifyKind(entry.Date, DateTimeKind.Utc));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsArchiveFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or InvalidOperationException;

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
