using FsStream = SkyCD.IO.FileSystem.Stream;
using SkyCD.IO.FileSystem.Exceptions;
using SharpCompress.Compressors.Xz;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;
using SkyCD.SDK.Scanning.Indexing;
using SkyCD.Plugin.Metadata.Archives.Models;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Xz.Parsing;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using FsFile = SkyCD.IO.FileSystem.File;

namespace SkyCD.Plugin.Metadata.Archives.FileFormats.Xz.Import;

/// <summary>
/// Extracts the single xz stream into a unique temporary directory with bounded resource usage and
/// exposes it as a host index work item. Disposing the returned set deletes the directory.
/// </summary>
internal static class XzIndexWorkItems
{
    private const int CopyBufferBytes = 81_920;

    public static async Task<IndexWorkItemSet> CreateAsync(
        IndexWorkItemRequest request,
        ArchiveIndexLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        limits.Validate();

        var workspace = FsDirectory.CreateTempDirectory("skycd-xz-index-");

        try
        {
            await using var source = await request.OpenSource(cancellationToken).ConfigureAwait(false);
            using var sourceWorkspace = source.CanSeek ? null : FsDirectory.CreateTempDirectory("skycd-xz-buffer-");
            using var sourceLease = sourceWorkspace is null
                ? null
                : await FsFile.CopyToTempFileAsync(source, sourceWorkspace.GetFilePath(".skycd-xz-source"), cancellationToken).ConfigureAwait(false);
            var bufferedSource = sourceLease?.Stream;
            var archiveStream = bufferedSource ?? source;

            var status = XzStreamHeader.Read(archiveStream);
            if (status != XzHeaderStatus.Valid)
            {
                workspace.Dispose();
                return IndexWorkItemSet.Empty;
            }

            var name = ArchiveEntryName.DeriveFromFileName(request.FileName, ".txz", ".xz");
            var fullPath = Path.GetFullPath(Path.Combine(workspace.Path, name));

            long written;
            try
            {
                written = await ExtractAsync(archiveStream, fullPath, limits.MaxEntryBytes, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (StreamCopyLimitExceededException)
            {
                workspace.Dispose();
                return IndexWorkItemSet.Empty;
            }

            request.Progress?.Report(100);
            var item = new IndexWorkItem(name, written, token => OpenExtractedAsync(fullPath, token));
            return new IndexWorkItemSet([item], () =>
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

    private static async Task<long> ExtractAsync(
        Stream archiveStream,
        string fullPath,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        archiveStream.Position = 0;
        await using var input = new XZStream(archiveStream);
        await using var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);

        return await FsStream.CopyBoundedAsync(input, output, maxBytes, cancellationToken).ConfigureAwait(false);
    }

    private static Task<Stream> OpenExtractedAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    private static bool IsArchiveFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or InvalidOperationException or SharpCompress.Common.SharpCompressException
            or System.Security.Cryptography.CryptographicException;

}
