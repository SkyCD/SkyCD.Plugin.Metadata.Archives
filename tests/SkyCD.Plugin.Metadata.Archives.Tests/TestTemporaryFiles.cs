using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

internal sealed class TestTemporaryFiles(string prefix = "skycd-test-") : IPluginTemporaryFileService
{
    internal static TestTemporaryFiles Instance { get; } = new();

    public IPluginTemporaryDirectoryLease CreateDirectory(string? parentDirectory = null) =>
        new DirectoryLease(parentDirectory is null
            ? Directory.CreateTempSubdirectory(prefix)
            : Directory.CreateDirectory(Path.Combine(parentDirectory, prefix + Guid.NewGuid().ToString("N"))));

    public IPluginTemporaryFileLease Create(string fileName) => throw new NotSupportedException();

    public Task<IPluginTemporaryFileLease> CopyFromAsync(
        Stream source, string fileName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private sealed class DirectoryLease(DirectoryInfo directory) : IPluginTemporaryDirectoryLease
    {
        public string Path => directory.FullName;

        public string GetFilePath(string relativePath) => System.IO.Path.Combine(Path, relativePath);

        public Stream CreateFile(string relativePath) => File.Open(GetFilePath(relativePath), FileMode.CreateNew);

        public string CreateSubdirectory(string relativePath) => Directory.CreateDirectory(GetFilePath(relativePath)).FullName;

        public void Dispose()
        {
            if (directory.Exists)
            {
                if (OperatingSystem.IsWindows())
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    };
                    foreach (var file in directory.EnumerateFiles("*", options))
                    {
                        if (file.IsReadOnly)
                        {
                            file.IsReadOnly = false;
                        }
                    }
                }

                directory.Delete(recursive: true);
            }
        }
    }
}
