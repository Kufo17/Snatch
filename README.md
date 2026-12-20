<p align="center"><img src="docs/images/icon.png" width="84" alt=""></p>
<h1 align="center">Snatch</h1>
<p align="center">A lightweight Windows media downloader. One shortcut, one click, done.</p>
<p align="center">
  <a href="https://github.com/Kufo17/Snatch/releases/latest/download/Snatch-Setup-x64.exe"><strong>Download for Windows x64</strong></a> ·
  <a href="https://github.com/Kufo17/Snatch/releases/latest/download/Snatch-Portable-x64.zip">Portable ZIP</a> ·
  <a href="https://github.com/Kufo17/Snatch/releases/latest">Release notes and checksums</a>
</p>

Open a video or post in your browser. Press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Shift</kbd> + <kbd>D</kbd> and click a media type. Snatch reads the active tab, shows progress beside your cursor and plays a short glass chime when the file is ready.

<p align="center">
  <img src="docs/images/menu.png" width="292" alt="Media picker with Video, Audio, Image and Carousel">
  &nbsp;&nbsp;
  <img src="docs/images/progress.png" width="384" alt="Download at 34 percent with size, speed, stop and hide controls">
</p>

### Pick the media, Snatch handles the format

You can also press a number to choose an action or <kbd>Esc</kbd> to close the menu.

| Key | Action | Saved file |
| --- | --- | --- |
| **1** | Video | MP4 with H.264 video and AAC audio when the source has sound |
| **2** | Audio | MP3 at 320 kbps |
| **3** | Image | A video’s cover, the first photo in a post, or a direct image. JPEG for opaque images and PNG for transparency |
| **4** | Carousel | Up to 100 items from a single post, numbered in order and converted individually |

Choose **Image** on a video page to save the highest-resolution cover Snatch can identify and retrieve. This works with public YouTube videos and Shorts, Instagram Reels and video posts, TikTok, Vimeo, Facebook, X and other supported sites when the publisher exposes cover metadata. Snatch skips the video download and never substitutes a screenshot or a frame from the video. If no usable cover is available, it shows an error. On mixed posts, Image still selects the first photo and Carousel keeps the original order.

Snatch requests the best source the provider can access. It keeps compatible streams, merges separate tracks and converts only what needs changing. It never enlarges the picture. Encoding can take time on large videos. A higher audio bitrate cannot restore detail missing from the source.

For equivalent sources, Snatch prefers H.264 and AAC. When video conversion is necessary, it checks NVIDIA NVENC, AMD AMF and Intel Quick Sync with a short test encode. It falls back to software if the driver fails. The progress panel distinguishes merging from conversion and estimates time remaining when FFmpeg reports enough information.

Three downloads can run at once. Extra jobs wait in order. Snatch retries transient network failures up to twice. Use the progress panel to switch between jobs, cancel a transfer or hide the panel. The tray menu brings active downloads back.

## Install

Use **Windows 10 or 11 x64**. The app includes the .NET runtime. No browser extension, Python installation or administrator account is required.

1. Choose the **installer** for a Start menu shortcut and optional launch at sign-in. For a **portable** copy, extract the whole ZIP to a writable directory, keep `portable.flag` and open `Snatch.exe`.
2. Allow about 1 GB of free space for setup, plus room for your media and temporary files. On first launch Snatch downloads and verifies roughly 210 MB of media tools from their publishers. Follow setup in **Settings → About Snatch**.
3. Focus the loaded page and use the shortcut. If the address is unavailable, paste an HTTP or HTTPS link into the prompt. Saved files go to `%USERPROFILE%\Downloads\Snatch` by default.

The packages are **unsigned**. Download from [the official release](https://github.com/Kufo17/Snatch/releases/latest) and compare the hash with its `SHA256SUMS.txt` before opening a file. Run this in PowerShell in the folder containing your download, substituting the ZIP name for the portable build.

```powershell
Get-FileHash .\Snatch-Setup-x64.exe -Algorithm SHA256
```

## Make it yours

<p align="center"><img src="docs/images/settings.png" width="818" alt="Snatch General settings on Windows showing the shortcut, startup, sound and language"></p>

Click the tray icon to open Settings. Closing the window keeps Snatch running. Right-click the icon to open your download folder, view active jobs or exit.

- **General** lets you change the shortcut, toggle the chime and startup, or switch between English and Ukrainian. If another program owns your shortcut, choose a different combination.
- **Downloads** lets you select a local folder or mapped drive. Snatch chooses the format automatically.
- **File naming** supports `{title}`, `{author}`, `{source}`, `{date}`, `{id}` and `{index}`. Include at least one field. Changes save automatically when you pause typing or leave the page. An incomplete pattern keeps the last valid template in use. Existing files keep their names. Snatch adds a number to resolve conflicts.
- **About Snatch** shows versions, app updates and media tool updates.

<details>
<summary>See the Downloads panel and completion indicator</summary>

<img src="docs/images/downloads.png" width="818" alt="Download folder and automatic media formats on the fallback glass surface">
<img src="docs/images/completion.png" width="384" alt="Completed download">

</details>

The interface uses Windows desktop blur where available. When transparency is unavailable, Snatch uses a solid background. Motion follows Windows animation preferences.

## Supported websites and browsers

Snatch uses [yt-dlp's video and audio extractors](https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md) and [gallery-dl's gallery extractors](https://codeberg.org/mikf/gallery-dl/src/branch/master/docs/supportedsites.md). Examples include public YouTube and Vimeo videos, SoundCloud tracks and supported Reddit or Instagram posts. Availability varies by page, region and site changes. Direct image links and some structured, same-origin image galleries also work.

Use a single post or video. Snatch skips live streams and limits broad gallery requests. It does not sign in to sites or bypass DRM. Use it only for content you have permission to save.

Chrome and Edge have been tested on Windows 11. See [browser support and troubleshooting](docs/BROWSERS.md) for Firefox, Brave, Opera, Vivaldi and other browsers.

**Format limits.** Animated image files are saved as still images. MP3 is stereo or mono. Compatibility encoding can reduce precision for HDR or 10-bit video. Odd video dimensions are preserved using H.264 4:4:4, which some older devices cannot play.

## Updates, privacy and removal

At startup, Snatch checks [stable GitHub Releases](https://github.com/Kufo17/Snatch/releases) at most once a day under normal conditions. **Check for updates** refreshes the status manually. Review the notes and choose whether to download. Snatch checks the installer against its SHA-256 digest and waits for you to run it. Portable users can instead download the new ZIP, exit Snatch and replace the program files while keeping `Data`. **Update tools** manages the media utilities separately.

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

[Testing](docs/TESTING.md) · [Architecture](ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [MIT license](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
