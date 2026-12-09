using System.Reflection;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Logging;
using SkyCD.SDK.Services;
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
            type.GetConstructor([typeof(IPluginTemporaryFileService), typeof(ILogger)]) is not null);
    }
}
