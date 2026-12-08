using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

internal sealed class TestTemporaryFiles(string prefix = "skycd-test-") : IPluginTemporaryFileService
{
    internal static TestTemporaryFiles Instance { get; } = new();

    public IPluginTemporaryDirectoryLease CreateDirectory() => new DirectoryLease(Directory.CreateTempSubdirectory(prefix));

    public IPluginTemporaryFileLease Create(string fileName) => throw new NotSupportedException();

    public IPluginTemporaryFileLease CreateInDirectory(string fileName, string parentDirectory) =>
        throw new NotSupportedException();

    public Task<IPluginTemporaryFileLease> CopyFromAsync(
        Stream source, string fileName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private sealed class DirectoryLease(DirectoryInfo directory) : IPluginTemporaryDirectoryLease
    {
        public string Path => directory.FullName;

        public void Dispose()
        {
            if (directory.Exists)
            {
                directory.Delete(recursive: true);
            }
        }
    }
}
