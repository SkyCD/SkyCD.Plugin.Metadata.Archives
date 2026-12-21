using System.Reflection;
using SkyCD.SDK.Plugins;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.FileSystem.Temporary;
using Xunit;

namespace SkyCD.Plugin.Metadata.Archives.Tests;

public sealed class PluginAssemblyTests
{
    [Fact]
    public void AssemblyExposesPluginCapabilities()
    {
        var assembly = Assembly.Load("SkyCD.Plugin.Metadata.Archives");

        Assert.Contains(assembly.GetExportedTypes(), type =>
            !type.IsAbstract && type.IsAssignableTo(typeof(IPluginCapability)) &&
            type.GetConstructor([typeof(ITemporaryFileService), typeof(ILogger)]) is not null);
    }
}
