# Third-party notices

Snatch's MIT license covers the project's original source and assets. The packages below retain their own terms.

## Distributed with the Windows build

- **Microsoft .NET 10 and Windows Desktop Runtime**. Copyright .NET Foundation and contributors. Both runtime packs use the MIT license and include third-party components. Release builds copy the exact runtime packages' notices into the Licenses folder. See the [.NET runtime](https://github.com/dotnet/runtime), [WPF](https://github.com/dotnet/wpf) and [Windows Forms](https://github.com/dotnet/winforms) sources.
- **NSIS 3.13**. The installer uses the Unicode installer stub, standard plug-ins and zlib compression. Copyright 1999–2026 NSIS contributors, zlib/libpng license. See the [NSIS source and license](https://nsis.sourceforge.io/License) and the supplied Licenses/NSIS-COPYING.txt.

## Separate executables acquired from upstream

The installer and portable ZIP omit the following binaries. Snatch downloads them directly to the user's engine directory and starts them as separate processes. The table lists the initial versions. Settings → About Snatch reports installed versions after updates.

| Component | Bootstrap version | Terms and source |
| --- | --- | --- |
| yt-dlp Windows executable | [2026.12.12](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12) | yt-dlp contributors. The source uses the Unlicense. Upstream distributes the PyInstaller executable under [GPLv3 or later](https://github.com/yt-dlp/yt-dlp#licensing). See [bundled libraries](https://github.com/yt-dlp/yt-dlp/blob/2026.12.12/THIRD_PARTY_LICENSES.txt). |
| yt-dlp-ejs | Included with yt-dlp | [Upstream's EJS guidance](https://github.com/yt-dlp/yt-dlp/wiki/EJS) and [source](https://github.com/yt-dlp/ejs). Unlicense with MIT and ISC components. Snatch uses the bundled solver with Deno. |
| gallery-dl Windows executable | [1.32.23](https://codeberg.org/mikf/gallery-dl/releases/tag/v1.32.23) | Mike Fährmann and contributors. See [GPLv2 and source](https://codeberg.org/mikf/gallery-dl/src/tag/v1.32.23/LICENSE). |
| Deno x86_64-pc-windows-msvc | [2.9.9](https://github.com/denoland/deno/releases/tag/v2.9.9) | Copyright 2018–2026 the Deno authors. [MIT license and source](https://github.com/denoland/deno/blob/v2.9.9/LICENSE.md). |
| FFmpeg and FFprobe | [9.1](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) | FFmpeg developers. Gyan Doshi's [Windows essentials build](https://www.gyan.dev/ffmpeg/builds/) uses [GPLv3 or later](https://www.gnu.org/licenses/gpl-3.0.html). See [FFmpeg source](https://github.com/FFmpeg/FFmpeg/commit/74e4393595) and [linked libraries](https://www.gyan.dev/ffmpeg/builds/#libraries). |

The two Python-based Windows executables include their own interpreters. See the [Python Software Foundation license](https://docs.python.org/3/license.html) and each upstream distribution for bundled components. Redistributing a local engine cache would require addressing the licenses and corresponding source obligations of those binaries separately.

## How engine updates work

The initial download uses fixed HTTPS URLs and SHA-256 digests in EngineFeed.cs. A manual update reads stable releases from the same repositories. GitHub supplies SHA-256 in its asset metadata and gallery-dl publishes SHA256SUMS on Codeberg. This trusts the release publishers and their HTTPS services. These checks do not authenticate publisher signatures.

Snatch verifies the package before extracting or starting it. ZIP extraction copies only the expected executables. Each new tool has to pass a version probe before Snatch switches the active manifest. An unreachable publisher leaves its tool on the verified installed version while other tools can update. An integrity failure stops the entire update. The next session verifies installed files against the recorded hashes and can fall back to the backup manifest.
