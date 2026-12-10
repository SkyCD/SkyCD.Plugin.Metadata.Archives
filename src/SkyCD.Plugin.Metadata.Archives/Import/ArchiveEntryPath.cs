using System;
using System.IO;
using SkyCD.IO.FileSystem.Enums;
using SkyCD.IO.FileSystem.Exceptions;
using SkyCD.IO.FileSystem.Results;
using FsPath = SkyCD.IO.FileSystem.Path;

namespace SkyCD.Plugin.Metadata.Archives.Import;

// Adapts the filesystem API to scanners that skip entries they cannot stage.
internal static class ArchiveEntryPath
{
    internal static EntryNameResult? NormalizeOrNull(string? name, EntryPathRules rules = EntryPathRules.None)
    {
        try
        {
            return FsPath.NormalizeEntryName(name, rules);
        }
        catch (EmptyEntryNameException)
        {
            return null;
        }
    }

    internal static string? ResolveUnderRootOrNull(string root, string name, bool skipInvalidPaths = false)
    {
        try
        {
            return FsPath.ResolveUnderRoot(root, name);
        }
        catch (PathOutsideRootException)
        {
            return null;
        }
        catch (Exception exception) when (skipInvalidPaths
                                          && exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return null;
        }
    }
}
