<p align="center"><img src="docs/images/icon.png" width="106" alt="Birch download icon"></p>
<h1 align="center">Snatch</h1>
<p align="center">Save video, audio, images and carousels from your active browser tab on Windows.</p>
<p align="center">
  <a href="https://github.com/Kufo17/Snatch/releases/latest/download/Snatch-Setup-x64.exe"><strong>Download for Windows x64</strong></a> ·
  <a href="https://github.com/Kufo17/Snatch/releases/latest/download/Snatch-Portable-x64.zip">Portable ZIP</a> ·
  <a href="https://github.com/Kufo17/Snatch/releases/latest">Release notes and SHA-256</a>
</p>

## Snatch 1.0.0 — Birch

Open a video or post, press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Shift</kbd> + <kbd>D</kbd>, then choose what to save. Snatch runs in the notification area. Once the file is ready, click **Download complete** to find it in Explorer.

<p align="center">
  <img src="docs/images/settings.png" width="504" alt="Single-page Snatch settings with the shortcut, save folder, filename pattern, startup, sound and language">
  <img src="docs/images/menu.png" width="278" alt="The four keyboard-accessible media choices">
</p>

### Choose a format

Click a row, press a number or use <kbd>↑</kbd> and <kbd>↓</kbd> with <kbd>Enter</kbd>. Press <kbd>Esc</kbd> to dismiss the selector. If the browser address is unavailable, paste an HTTP or HTTPS link into the prompt.

| Key | Action | Saved file |
| --- | --- | --- |
| **1** | Video | MP4 with H.264 video and AAC audio when the source has sound |
| **2** | Audio | MP3 at 320 kbps |
| **3** | Image | A video’s cover, the first photo in a post, or a direct image. JPEG for opaque images and PNG for transparency |
| **4** | Carousel | Up to 100 items from a single post, numbered in order and converted individually |

Three jobs can run together. Extra jobs wait in order. A thin strip of moss shows progress for the current stream or processing step. When the total is unknown, a short section moves back and forth. Hover for transfer details. You can cancel a job, hide its notification or retry a failed download. To restore hidden jobs, right-click the tray icon and choose **Show downloads**.

<p align="center">
  <img src="docs/images/progress.png" width="394" alt="Active download with speed, progress, cancel and hide controls">
  <img src="docs/images/completion.png" width="394" alt="Completed file with a checkmark and a two-leaf sprout">
</p>

## Install

Use **Windows 10 or 11 x64**. The app includes the .NET runtime. No browser extension, Python installation or administrator account is required.

1. Choose the **installer** for a Start menu shortcut and optional launch at sign-in. For a **portable** copy, extract the whole ZIP to a writable directory, keep `portable.flag` and open `Snatch.exe`.
2. Allow about 1 GB of free space for setup, plus room for your media and temporary files. On first launch Snatch downloads and verifies roughly 210 MB of media tools from their publishers. Follow setup in **Settings → About Snatch**.
3. Focus the loaded page and use the shortcut. Saved files go to `%USERPROFILE%\Downloads\Snatch` by default.

The packages are **unsigned**. Download from [the official release](https://github.com/Kufo17/Snatch/releases/latest) and compare the hash with its `SHA256SUMS.txt` before opening a file. Run this in PowerShell in the folder containing your download, substituting the ZIP name for the portable build.

```powershell
Get-FileHash .\Snatch-Setup-x64.exe -Algorithm SHA256
```

## Settings and tray

Left-click the tray icon to open Settings. Right-click it for **Open downloads**, **Settings** and **Quit Snatch**. Closing Settings leaves the shortcut active.

- Click the keycaps to record a shortcut with Ctrl or Alt plus a letter, digit or F1–F11. Esc cancels recording. If the shortcut is in use, the existing one stays active.
- Browse to a local folder or mapped drive. Pick **Original title**, **Author – Title**, **Date – Title** or **Custom**. The editor previews the filename and saves valid changes automatically. Incomplete edits leave the last valid template in use.
- Templates support `{title}`, `{author}`, `{source}`, `{date}`, `{id}` and `{index}`. Existing files keep their names. Snatch adds a number for duplicates.
- In **Settings → Language**, choose **English**, **Українська** or **Español**. You can also set startup at sign-in or turn off all three sound effects. Motion follows Windows animation preferences.

<details>
<summary>Tray, custom filenames, errors and About</summary>

<p align="center">
  <img src="docs/images/tray.png" width="264" alt="Tray menu">
  <img src="docs/images/error.png" width="430" alt="A connection error with Retry">
</p>
<p align="center">
  <img src="docs/images/naming.png" width="393" alt="Custom template and live preview">
  <img src="docs/images/about.png" width="393" alt="About Snatch with program and media tool versions">
</p>

These screenshots show the Windows app with sample settings and notification data.

</details>

## Supported websites and browsers

Snatch uses [yt-dlp's video and audio extractors](https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md) and [gallery-dl's gallery extractors](https://codeberg.org/mikf/gallery-dl/src/branch/master/docs/supportedsites.md). Examples include public YouTube and Vimeo videos, SoundCloud tracks and supported Reddit or Instagram posts. Availability varies by page, region and site changes. Direct image links and some structured, same-origin image galleries also work.

Use a single post or video. Snatch skips live streams and limits broad gallery requests. It does not sign in to sites or bypass DRM. Use it only for content you have permission to save.

Chrome and Edge have been tested on Windows 11. See [browser support and troubleshooting](docs/BROWSERS.md) for Firefox, Brave, Opera, Vivaldi and other browsers.

### Media quality

Choose **Image** on a video page to save the highest-resolution cover Snatch can identify and retrieve. This works with public YouTube videos and Shorts, Instagram Reels and video posts, TikTok, Vimeo, Facebook, X and other supported sites when the publisher exposes cover metadata. Snatch skips the video download and never substitutes a screenshot or a frame from the video. If no usable cover is available, it shows an error. On mixed posts, Image still selects the first photo and Carousel keeps the original order.

Snatch requests the best source the provider can access. It keeps compatible streams, merges separate tracks and converts only what needs changing. It never enlarges the picture. Encoding can take time on large videos. A higher audio bitrate cannot restore detail missing from the source.

For equivalent sources, Snatch prefers H.264 and AAC. When video conversion is necessary, it checks NVIDIA NVENC, AMD AMF and Intel Quick Sync with a short test encode. It falls back to software if the driver fails. The notification distinguishes merging from conversion and estimates time remaining when FFmpeg reports enough information.

Transient network failures get up to two retries. A carousel keeps the order of the post. Click its completion notification to reveal the first file.

**Format limits.** Animated image files are saved as still images. MP3 is stereo or mono. Compatibility encoding can reduce precision for HDR or 10-bit video. Odd video dimensions are preserved using H.264 4:4:4, which some older devices cannot play.

## Updates, privacy and removal

At startup, Snatch checks [stable GitHub Releases](https://github.com/Kufo17/Snatch/releases) at most once a day under normal conditions. Open **Settings → About Snatch** to **Check for updates** or **Update media tools** separately. Review the release notes and choose whether to download. Snatch checks the installer against its SHA-256 digest and waits for you to run it. Portable users can instead download the new ZIP, exit Snatch and replace the program files while keeping `Data`.

If a media tool publisher is unreachable, Snatch keeps that tool’s verified copy and continues checking the others. The status below the tools lists any that need a retry.

Settings, verified tools, the update cache and limited diagnostics stay in `%LOCALAPPDATA%\Snatch` or the portable `Data` folder. Snatch keeps no browsing or download history. Read [Security and privacy](SECURITY.md) for network access, clipboard handling and verification limits.

Exit from the tray before uninstalling through Windows **Installed apps**. For portable use, disable startup before removing the extracted directory. Move any media saved inside it somewhere safe first.

## Build and test

Use Windows x64, PowerShell 7.2+ and the [.NET 10 x64 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). CI uses SDK 10.0.405. From the repository root, run the following commands.

```powershell
dotnet build Snatch.slnx -c Release
dotnet run --project tests/Snatch.Tests -c Release
dotnet run --project src/Snatch -c Release -- --settings
```

Exit the development copy before building the self-contained installer and portable archive.

```powershell
pwsh -NoProfile -File .\build\Release.ps1
```

The script runs the tests, publishes for `win-x64`, verifies NSIS 3.13 and writes the packages, checksums and notes to `artifacts\`. A clean build needs internet access. A local SDK under `.tools\dotnet` takes precedence when present.

## License and acknowledgements

Snatch is available under the [MIT license](LICENSE). Thanks to the contributors to yt-dlp, yt-dlp-ejs, gallery-dl, FFmpeg, FFprobe, Deno, .NET, WPF, Windows Forms and NSIS. See [third-party notices](THIRD_PARTY_NOTICES.md) for versions, sources and licenses.

[Testing](docs/TESTING.md) · [Architecture](ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md)
