using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Ace.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Arc.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Arj.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Bzip2.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Cab.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Gzip.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Lha.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Rar.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.SevenZip.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Tar.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Xz.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Zip.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Zoo.Import;
using SkyCD.Plugin.Metadata.Archives.FileFormats.Zstd.Import;
using SkyCD.Plugin.Metadata.Archives.Models;

using SkyCD.SDK.Capabilities.Logging;

namespace SkyCD.Plugin.Metadata.Archives;

/// <summary>
/// Archive metadata provider. When the host scans a path and metadata providers are enabled, it contributes
/// the entries of supported archives as extra work items so they can be inspected. The plugin dispatches to
/// one format reader per extension; readers extract into a temporary directory with bounded resource usage
/// and the returned set removes those files when disposed.
/// </summary>
public sealed class ArchivesIndexPlugin : IMetadataGatherer, IPluginLoggerConsumer
{
    public string SourceId => "SkyCD.Plugin.Metadata.Archives";
    public string DisplayName => "Archives Index";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.Index;

    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object> properties) => input.IndexSource is not null && input.IndexQueue is not null;

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (input.IndexSource is not { } source || input.IndexQueue is not { } queue)
            return MetadataGatheringResult.Skip(SourceId);

        var items = await GetWorkItemsAsync(source, cancellationToken).ConfigureAwait(false);
        queue.Enqueue(items);
        return MetadataGatheringResult.Success(SourceId);
    }

    private readonly ArchiveIndexLimits limits;
    private readonly IPluginTemporaryFileService temporaryFiles;

    private IPluginLogger? logger;

    public void InitializeLogger(IPluginLogger logger) => this.logger = logger;

    public ArchivesIndexPlugin(IPluginTemporaryFileService temporaryFiles) : this(temporaryFiles, ArchiveIndexLimits.Default)
    {
    }

    internal ArchivesIndexPlugin(IPluginTemporaryFileService temporaryFiles, ArchiveIndexLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(temporaryFiles);
        limits.Validate();
        this.limits = limits;
        this.temporaryFiles = temporaryFiles;
    }

    /// <summary>Gets the typed diagnostics for entries the last call skipped while contributing work items.</summary>
    public IReadOnlyList<string> LastDiagnostics { get; private set; } = [];

    public async Task<IndexWorkItemSet> GetWorkItemsAsync(IndexWorkItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        LastDiagnostics = [];

        if (HasExtension(request.FileName, ".tar")
            || TarMetadataWorkItems.IsCompressedTarName(request.FileName)
            || TarMetadataWorkItems.IsCompressedTarName(request.SourcePath))
        {
            return await TarMetadataWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsGzipFile(request.FileName))
        {
            return await GzipIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsBzip2File(request.FileName))
        {
            return await Bzip2IndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsXzFile(request.FileName))
        {
            return await XzIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsZstdFile(request.FileName))
        {
            return await ZstdIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (HasExtension(request.FileName, ".zip"))
        {
            return await ZipIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsSevenZipFile(request.FileName))
        {
            return await SevenZipIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsRarFile(request.FileName))
        {
            return await RarIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (IsLhaFile(request.FileName))
        {
            return await LhaIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (HasExtension(request.FileName, ".cab"))
        {
            var result = await CabIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken)
                .ConfigureAwait(false);
            LogSkippedEntries("CAB", result.Skipped.Select(entry => entry.Code));
            LastDiagnostics = result.Skipped
                .Select(entry => string.IsNullOrEmpty(entry.Name)
                    ? $"{entry.Code}: {entry.Reason}"
                    : $"{entry.Code}: {entry.Name}: {entry.Reason}")
                .ToList();
            return result.WorkItems;
        }

        if (HasExtension(request.FileName, ".arj"))
        {
            return await ArjIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (HasExtension(request.FileName, ".arc"))
        {
            return ApplyDiagnostics("ARC", await ArcIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken)
                .ConfigureAwait(false));
        }

        if (HasExtension(request.FileName, ".zoo"))
        {
            return await ZooIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken).ConfigureAwait(false);
        }

        if (HasExtension(request.FileName, ".ace"))
        {
            return ApplyDiagnostics("ACE", await AceIndexWorkItems.CreateAsync(request, limits, temporaryFiles, cancellationToken)
                .ConfigureAwait(false));
        }

        return IndexWorkItemSet.Empty;
    }

    private IndexWorkItemSet ApplyDiagnostics(string format, ArchiveIndexResult result)
    {
        LogSkippedEntries(format, result.Skipped.Select(entry => entry.Code));
        LastDiagnostics = result.Skipped.Select(entry => entry.Describe()).ToList();
        return result.WorkItems;
    }

    private void LogSkippedEntries(string format, IEnumerable<string> codes)
    {
        if (logger?.IsEnabled(PluginLogLevel.Debug) != true)
        {
            return;
        }

        foreach (var group in codes.GroupBy(code => code, StringComparer.Ordinal))
        {
            logger.Log(PluginLogLevel.Debug, $"{format} indexing skipped {group.Count()} items ({group.Key}).");
        }
    }

    private static bool HasExtension(string fileName, string extension) =>
        string.Equals(Path.GetExtension(fileName), extension, StringComparison.OrdinalIgnoreCase);

    private static bool IsSevenZipFile(string fileName) => HasExtension(fileName, ".7z");

    private static bool IsRarFile(string fileName) => HasExtension(fileName, ".rar");

    private static bool IsLhaFile(string fileName) =>
        EndsWith(fileName, ".lha") || EndsWith(fileName, ".lzh");

    private static bool IsBzip2File(string fileName) =>
        EndsWith(fileName, ".bz2") || EndsWith(fileName, ".bz");

    private static bool IsGzipFile(string fileName) =>
        EndsWith(fileName, ".gz") || EndsWith(fileName, ".gzip");

    private static bool IsXzFile(string fileName) =>
        EndsWith(fileName, ".xz");

    private static bool IsZstdFile(string fileName) =>
        EndsWith(fileName, ".zst");

    private static bool EndsWith(string fileName, string suffix) =>
        fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
}
