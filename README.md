# Archive Contents for SkyCD

Browse files inside supported archives when you scan media. SkyCD can run compatible metadata providers on the extracted entries.

## Install and use

Open **Options → Plugins → Browse** in SkyCD 3. Search for **Archive Contents**, install it, and restart SkyCD. Scan or rescan the media you want the plugin to inspect.

## Supported formats

- [ZIP (`.zip`)](https://support.pkware.com/pkzip/appnote)
- [7z (`.7z`)](https://www.7-zip.org/7z.html)
- [RAR (`.rar`)](https://www.rarlab.com/technote.htm)
- [TAR (`.tar`) and gzip-compressed TAR (`.tar.gz`, `.tgz`)](https://www.gnu.org/software/tar/manual/html_node/gzip.html)
- [gzip (`.gz`, `.gzip`)](https://www.rfc-editor.org/rfc/rfc1952)
- [bzip2 (`.bz2`, `.bz`, `.tbz`, `.tbz2`)](https://sourceware.org/bzip2/)
- [XZ (`.xz`, `.txz`)](https://tukaani.org/xz/format.html)
- [Zstandard (`.zst`, `.tzst`)](https://www.rfc-editor.org/rfc/rfc8878)
- [LHA (`.lha`, `.lzh`)](https://en.wikipedia.org/wiki/LHA_(file_format))
- [Cabinet (`.cab`)](https://learn.microsoft.com/en-us/windows/win32/msi/cabinet-files)
- [ARJ (`.arj`)](https://www.arjsoftware.com/)
- [ARC (`.arc`)](https://en.wikipedia.org/wiki/ARC_(file_format))
- [ZOO (`.zoo`)](https://en.wikipedia.org/wiki/Zoo_(file_format))
- [ACE (`.ace`)](https://en.wikipedia.org/wiki/ACE_(compressed_file_format))

## Run the tests

With the .NET 10 SDK and read access to the SkyCD GitHub Packages NuGet source, run these commands from the repository root:

    git clone --branch main https://github.com/SkyCD/SkyCD.git .host/SkyCD
    dotnet test tests/SkyCD.Plugin.Metadata.Archives.Tests/SkyCD.Plugin.Metadata.Archives.Tests.csproj -c Release

## License

[MIT](LICENSE). Bundled dependencies retain their own licenses.
