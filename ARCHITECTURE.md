# How Snatch works

## Application lifetime

Snatch is a Windows x64 tray application built with WPF and [.NET 10 LTS](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). A per-session mutex selects one instance. A second interactive launch signals that instance to open Settings. Closing Settings leaves the tray icon and shortcut active.

`App.xaml.cs` owns the WPF dispatcher, notification icon, hotkey, browser capture and download queue. Workers report changes through the dispatcher. On exit, Snatch cancels outstanding operations, waits for workers and disposes the tray icon, hotkey and sound player.

## From shortcut to file

1. `SystemIntegration/Shortcut.cs` registers **Ctrl + Alt + Shift + D** by default with [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) and `MOD_NOREPEAT`. A replacement must register before the previous shortcut is released.
2. Snatch captures the foreground window, process, cursor position and monitor work area. Browser adapters inspect native address controls on bounded workers. A controlled shortcut fallback applies only to recognized browsers. See [browser capture](docs/BROWSERS.md).
3. The menu appears without a network request. Selecting one of the four actions creates an in-memory job with the destination and naming template in effect at selection time.
4. `DownloadQueue` runs three jobs at most and starts waiting jobs in arrival order. Network failures get up to two retries after 1 and 2 seconds. Rate limits use 10 and 20 seconds. Permanent failures stop immediately. Cancellation interrupts transfers, child processes and retry waits.
5. `DownloadPipeline` obtains verified tools and creates a hidden, unique staging folder inside the destination. Video and audio use yt-dlp with Deno and bundled EJS. Snatch requests the best available streams for one item. Gallery downloads use gallery-dl to inspect the post and preserve attachment order. Image selects the first still in a mixed post. Carousel accepts up to 100 items. Direct images and one explicit same-origin ImageGallery remain supported.
6. FFprobe inspects each staged input. The normalizer keeps compatible files, copies compatible tracks, and verifies converted output before publishing. Single items and carousel items follow the same policy.
7. `FileNaming` expands the template, sanitizes Windows names and moves files without replacing existing ones. Snatch verifies every item before the first move and checks that all published files exist. Each move is atomic on the destination volume. A later failure can leave earlier items in place.

| Output | Conversion policy |
| --- | --- |
| MP4 | Copy compatible H.264 and AAC streams independently. Encode incompatible tracks with FFmpeg. Preserve dimensions, including odd sizes through 4:4:4 encoding. Silent video stays silent. |
| MP3 | Keep a matching 320 kbps MP3 or encode the selected audio at 320 kbps. Multichannel audio is downmixed to stereo if necessary. Conversion cannot restore lost quality. |
| JPEG and PNG | Preserve matching images. Test alpha samples when needed. Transparent pixels select PNG. Opaque images use high-quality JPEG. Image conversion uses the first frame. |

## Image selection

On unambiguous video pages, Image asks the native yt-dlp adapter for a small set of metadata fields in simulation mode. On other posts, gallery-dl gets first choice of photographs. Snatch can also use the poster of a single video attachment, one declared VideoObject or a video-specific Open Graph preview. It ignores page images and generic social cards. HTML references must stay on the page origin or an associated platform image host.

Snatch ranks covers by dimensions and provider quality labels. It tries up to eight native candidates and reserves two more attempts for fallbacks. Each image is limited to 32 MiB. Snatch checks signatures and probes the file before accepting it. The normalizer reuses the probe and applies the usual still-image policy. Failed candidates stay in temporary staging until cleanup.

## Video performance

The video selector ranks resolution, frame rate, dynamic range and source quality before codec compatibility. It leaves the audio-only selector independent. The downloader merges adaptive tracks in one yt-dlp invocation. A compatible MP4 then requires just one verification probe and a move. When conversion is needed, one FFmpeg command handles both tracks. The local MP4 writer skips the second full-file pass that would move the index to the front for progressive streaming.

Short, small clips go straight to software when their duration times pixel count is below two seconds of 720p. For other incompatible video, Snatch tries NVENC, AMF, then Quick Sync. The verified FFmpeg executable must produce four frames from a local synthetic signal. Concurrent requests share the result. An encoder failure starts a five-minute cooldown. A failed hardware conversion or invalid output triggers one software attempt using the original input and a separate output path. Cancellation, permission failures and full disks bypass this retry.

Software uses x264 veryfast at CRF 17. Each encoder gets a thread budget at launch based on logical CPU count and current encoding concurrency. Hardware encoding can produce larger files. Neither path forces a new frame rate or rescales the picture.

The optional pipeline observer aggregates elapsed time by phase in memory without receiving file names, URLs or command output. The desktop app runs without this observer. See [performance checks](docs/PERFORMANCE.md).

## Windows UI

`Desktop` places the selector and tray menu in the monitor work area using physical pixels and per-monitor DPI. Each download gets a non-activating notification anchored to the work area where it started. Additional cards wait if the stack is full. Active jobs can be hidden or cancelled. The tray menu offers **Show downloads** when a transfer is hidden.

Progress uses the reported percentage for each stream or processing stage. An unknown total uses a moving segment, stationary with reduced motion. Optional provider metadata supplies the title. After verification the queue passes the first actual published path to the completion card for Explorer. Paths stay in memory. Hover pauses the dismissal timer.

`BirchWindow` uses a transparent WPF window, a rounded birch surface and a separate decoration layer. Decoded PNGs are frozen and shared. `Motion` checks Windows animation preferences before starting transitions. High contrast uses system colors. English, Ukrainian and Spanish strings come from embedded JSON resources. All sound effects are embedded PCM files controlled by one preference.

## Preferences and updates

`TemplateAutosave` coalesces edits for 350 ms and flushes pending changes on navigation, deactivation or close. `FileNaming` validates templates when saving, reading and rendering. Invalid drafts leave the saved preference intact.

`PreferenceStore` writes schema 3 through a sibling temporary file. It preserves the valid download folder, naming template and custom shortcut from earlier settings. Older versions had no customization flag, so a shortcut equal to the old default receives the new default. Migration discards destination rules, concurrency and retry overrides. Future schemas block saving. The Windows Run key controls startup.

`Updates/AppUpdater.cs` checks [stable GitHub releases](https://github.com/Kufo17/Snatch/releases) at startup with a 24-hour cooldown. Manual checks respect GitHub rate limits. The updater compares semantic versions, displays plain-text notes and requires separate user actions to download and run a verified installer. See [security and privacy](SECURITY.md).

`Dependencies/DependencyManager.cs` handles media tools independently. It stages and probes new versions, switches the active manifest atomically and retains the previous manifest. Cleanup runs on first use in a later session so active jobs retain their original paths. [Third-party notices](THIRD_PARTY_NOTICES.md) list the sources.
