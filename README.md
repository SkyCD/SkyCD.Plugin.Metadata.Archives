[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.Archives?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.Archives?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Archives/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.Archives/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Archives/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.Archives/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Archives/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# Archive Contents

Compressed archive files pack many files into one, and a scan normally only sees the outer file.
This plugin lets SkyCD look inside supported archives while you scan and show their contents as
catalog entries. Every member appears with its size and modification date, and other metadata
plugins can inspect those inner files too. The plugin only reads: it never changes an archive and
never leaves extracted files behind, because the contents are read from a temporary copy that is
deleted right after the scan.

## What this plugin supports

When a scan collects metadata, every supported archive contributes its contents to the scan results:

- Multi-file archives list each member as an entry with its size and modification date. Folder
  paths stored inside the archive become folders in the results, so the internal structure is kept.
  - [ZIP](https://www.pkware.com/) (`.zip`)
  - [7z](https://www.7-zip.org/) (`.7z`)
  - [RAR](https://www.rarlab.com/) (`.rar`)
  - TAR (`.tar`) and compressed TARs (`.tar.gz`, `.tgz`, `.tar.bz2`, `.tbz`, `.tbz2`, `.tar.xz`,
    `.txz`, `.tar.zst`, `.tzst`)
  - Cabinet (`.cab`)
  - ARJ (`.arj`)
  - ARC (`.arc`)
  - ZOO (`.zoo`)
  - ACE (`.ace`)
  - LHA (`.lha`, `.lzh`)
- Single-file compressors contribute the one compressed file as a single entry named after the
  file itself: gzip (`.gz`, `.gzip`), bzip2 (`.bz2`, `.bz`), XZ (`.xz`), Zstandard (`.zst`).
  gzip also uses the original file name recorded inside the file when it stores one.

Archives are not unpacked recursively: an archive stored inside another archive appears as one
file entry.

## Not supported

- Password-protected content. Encrypted entries are skipped, and archives whose headers or
  structure are encrypted (RAR, ACE, 7z) are skipped as a whole. The plugin never asks for a
  password.
- Multi-volume RAR sets. A part of a split set is recognized and skipped instead of being indexed
  with missing pieces.
- Size ceilings, by default per archive: 100,000 entries, 256 MiB for a single entry and 1 GiB of
  total content. Entries over a ceiling are skipped.
- ZOO archives: members compressed with the LZH method are not extracted. Only stored and LZD
  members are.
- Damaged archives are skipped without failing the scan, and entries with unsafe paths (absolute
  paths or double-dot segments) are ignored.
- There is no way to write back into an archive or extract it to a folder of your choice. The
  plugin is read-only.

## How it works

1. Install the plugin.
2. Scan a folder or disc as usual. Archive contents are inspected as part of metadata collection,
   so a scan that skips metadata also skips archive contents.
3. After the scan, each supported archive appears in the results with its contents nested
   underneath as folders and files, each with a size and modification date. The archive itself
   stays in the results unchanged.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "Archive Contents" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Metadata.Archives.<version>.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Archives/releases).
2. A `.nupkg` file is a zip archive. Extract it and copy the files from its `lib/net10.0` folder
   into a new folder under your SkyCD plugin folder (set under **Options → Plugins → Plugin
   folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## License

[MIT](LICENSE). Bundled dependencies retain their own licenses:

- [RecursiveAI.OneArchive](third-party-licenses/RecursiveAI.OneArchive) (MIT OR Apache-2.0)

## Contributing

- Report bugs and request features through
  [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Archives/issues).
- To add a format or improve a reader, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK and read access to the SkyCD GitHub Packages NuGet feed.
- Build and test per project; the repository has no solution file:

      dotnet build src/SkyCD.Plugin.Metadata.Archives/SkyCD.Plugin.Metadata.Archives.csproj -c Release
      dotnet test tests/SkyCD.Plugin.Metadata.Archives.Tests/SkyCD.Plugin.Metadata.Archives.Tests.csproj -c Release

- Tests build small archives in memory and also use checked-in sample archives under
  `tests/SkyCD.Plugin.Metadata.Archives.Tests/Fixtures/` for formats the builders cannot produce.
  No external archive tools are needed to run them.