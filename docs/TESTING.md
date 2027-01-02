# Testing Snatch

## Offline suite

From the repository root on Windows x64 with the .NET 10 SDK, run the test executable.

```powershell
dotnet run --project tests/Snatch.Tests -c Release
```

The runner prints a result for each suite and exits with a nonzero code on failure. The tests use temporary files and controlled HTTP responses. They need no browser profile, GitHub credentials or media tools.

| Suite | What it checks |
| --- | --- |
| Browser | Adapter selection, URL normalization, partial edits and clipboard restoration conditions |
| Dependencies | Engine versions, package integrity, archive paths, timeouts, skipped publishers, cancellation and recovery after a failed update |
| Downloads | Provider arguments, progress parsing, post limits, safe filenames, three concurrent jobs, a FIFO queue, two transient retries and cancellation |
| Cover metadata | Native video identification, candidate sizes, original covers, alternate frames, playlists, signed URLs, structured video metadata and unrelated images |
| Image downloads | Photo and mixed post selection, metadata-only commands, host restrictions, direct images, missing covers and invalid HTTP responses over loopback |
| File naming | Debounced edits, closing with a pending change, invalid templates, sanitization and preservation of existing settings |
| Formats | Stream selection, H.264 and AAC reuse, MP3 encoding options, JPEG output, transparency detection and rejection of malformed probe data |
| Encoders | Driver probes, cache sharing, cooldowns, cancellation and software thread budgets |
| Processing | Stream copying, fallback, reported percentages, estimated time remaining and per-stage timing |
| Application updates | Semantic version ordering, stable releases, cooldown, rate limits, malformed responses, redirects, checksums and tamper detection |
| Settings | Migration from versions 1 and 2, default and custom shortcuts, folder preservation, persistence and recovery |
| Placement | Monitor work areas, mixed DPI, negative coordinates and taskbar edges |
| Birch | Filename presets, collision-safe completion paths, non-overlapping notification stacks and overflow |
| Accessibility | Windows UI Automation saves switch changes and restores the previous value on failure |
| Resources | English, Ukrainian and Spanish translation keys, media and error labels, embedded audio and textures |

## Media checks

See [performance checks](PERFORMANCE.md) for timed downloads against local DASH manifests and the measured conversion results.

The [fixture server](../tests/FixtureServer/README.md) generates local test media. In a Windows pipeline run, eight downloads with up to three jobs in parallel produced nine files. FFprobe and file hashes confirmed the following results.

| Source | Observed output |
| --- | --- |
| H.264 and AAC MP4 | Identical SHA-256 to the original file |
| VP9 and Opus WebM | H.264 and AAC MP4 at 640 × 360, 24 fps, with square pixels |
| Audio from MP4, M4A and WebM | Three MP3 files, each with one audio stream at 320,000 bit/s |
| Opaque RGBA PNG | 640 × 360 JPEG with 4:4:4 chroma sampling |
| Semi-transparent PNG | Original PNG preserved byte for byte |
| Carousel | Numbered JPEG followed by the transparent PNG |

These checks exercised the download providers and conversion pipeline. Browser behavior, desktop rendering, audio output and live release discovery require separate checks.

## Public image checks

On December 20, 2026, the Windows download pipeline saved the images below without importing cookies or signing in. Dimensions are from the saved JPEGs. Each result covers a particular public sample, and availability can change.

| Public sample | Output in pixels |
| --- | --- |
| YouTube video and Short | 640 × 480 and 1280 × 720 |
| Instagram Reel and video post | 1080 × 1920 and 612 × 612 |
| TikTok video | 540 × 960 |
| Vimeo video, using public video metadata after the native adapter requested authentication | 1280 × 720 |
| X single-video post | 676 × 1200 |
| Facebook video | 960 × 960 |
| Pinterest photograph | 599 × 411 |

An Instagram photograph returned HTTP 401 through gallery-dl. The other available metadata did not identify an original photo. Another Facebook video was restricted and an X post with two videos had no single cover. Wikimedia Commons rate-limited an image request. Additional Flickr and 500px examples failed extraction, and Pexels and Unsplash restricted access.

## Desktop workflow

1. Start the [local fixture](../tests/FixtureServer/README.md) in a separate terminal. Leave the server running.
2. Launch one copy of Snatch. Allow tool setup to finish, use **Ctrl + Alt + Shift + D**, and choose a dedicated folder under **Settings → Save to**. The script checks the destination without changing it.
3. In PowerShell 7 x64, set `$destination` to that folder and run each test separately. Keep the keyboard and mouse idle. Close any first-run browser dialog before retrying an interrupted check.

```powershell
$destination = Join-Path $env:TEMP 'SnatchQA'
$post = 'http://127.0.0.1:47329/post'
.\tests\Workflow.ps1 -Browser Chrome -Media Video -ExpectedFolder $destination
.\tests\Workflow.ps1 -Browser Edge -Media Audio -Url $post -ExpectedFolder $destination -InvokeButton
.\tests\Workflow.ps1 -Browser Edge -Media Image -Url $post -ExpectedFolder $destination
.\tests\Workflow.ps1 -Browser Chrome -Media Carousel -Url $post -ExpectedFolder $destination -InvokeButton
```

The script uses an isolated Chrome or Edge profile and a loopback URL. It checks the foreground process before sending input, verifies the four menu buttons and uses a number key, `-ArrowKeys` with Enter or the `-InvokeButton` UI Automation action. It checks that progress stays out of the foreground, watches for completion and looks for new nonempty output. Screenshots of Snatch windows go to `.tools\workflow`. Inspect the saved files against the fixture results above.

To check sound effects, enable them in Settings, run the first two lines below, then complete a short download within 30 seconds. Read the peak using the last line. A positive result indicates audio in Snatch’s Windows output session. Repeat with sound disabled and expect zero. Listening separately helps assess volume and character.

```powershell
. .\tests\AudioMeter.ps1
$meter = [SnatchMeter]::Listen((Get-Process Snatch).Id, 30000)
$meter.GetAwaiter().GetResult()
```

## Release checks

- Switch between English, Ukrainian and Spanish. Restart the app and check that the selected language persists. Click **About Snatch**, **Про Snatch** or **Acerca de Snatch** in the Settings header. Check that the About page opens immediately and the back arrow returns to Settings.
- Hide a transfer, restore it with **Show downloads** from the tray menu and confirm the command disappears once all transfers are visible.
- In a disposable Windows account, install the x64 package, verify the Start menu entry and startup choice, then sign out and back in. Launch twice and check that only one tray icon remains. Exit and uninstall. Confirm that the startup entry is gone and downloaded media remains.
- Open **Settings → About Snatch → Check for updates**. Compare the installed version with the latest published stable tag. An older build should show release notes and a download button. Confirm that **Run installer** appears only after verification and requires an explicit click. **Update media tools** handles media dependencies separately.
- Inspect menu, progress, error and settings windows over light and dark backgrounds. Try disabled transparency, reduced motion, high contrast and different monitor scales. Cancel a slow transfer and confirm that no partial output is published.
- Review [browser coverage](BROWSERS.md) before claiming compatibility. A generic fixture cannot establish support for a particular social platform. The repository’s `.github/workflows/windows.yml` defines packaging and installation checks for a disposable runner. Check the run for the exact release commit before reporting hosted CI results.
