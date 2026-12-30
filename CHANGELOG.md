# Changelog

## [2.0.1 — Birch](https://github.com/Kufo17/Snatch/releases/tag/v2.0.1) · 2026-12-30

- Give the Windows shortcut its own Birch icon so upgrades can replace the cached purple taskbar icon.
- Retry stalled media tool requests and skip redundant checksum downloads. If one publisher is unavailable, keep that tool’s verified copy and continue checking the others.
- Show when the tool updater is working, which tools changed and which ones need another try.

## [2.0.0 — Birch](https://github.com/Kufo17/Snatch/releases/tag/v2.0.0) · 2026-12-30

- Redesigned the Windows app with pale birch, moss, olive controls, motion preferences and a new multi-resolution icon.
- Added arrow-key selection, compact tray actions and single-page settings with filename presets and live previews.
- Stacked download notifications show real progress and reveal the saved file in Explorer. Hover pauses dismissal.
- Added local selection, completion and error sounds under one switch. Kept the existing settings schema and media conversion policies.

## [1.1.0](https://github.com/Kufo17/Snatch/releases/tag/v1.1.0) · 2026-12-20

- Use **Image** to save the best available cover on public video pages. Snatch reads metadata and checks the image without downloading the video. Photo and carousel selection stay the same.
- Try other declared covers if a candidate is missing or invalid. Show a localized message when a video has no usable cover.
- Save valid filename templates automatically after a short pause or when leaving Settings. Keep the last valid template while a field is incomplete. Remove the preview and Apply button.
- Add automated checks for thumbnail ranking, photo selection, inaccessible images, template validation and saved preferences.

## [1.0.1](https://github.com/Kufo17/Snatch/releases/tag/v1.0.1) · 2026-12-16

- Prefer H.264 and AAC when equivalent streams are available. Keep higher resolutions, frame rates and quality tiers ahead of codec preference.
- Pass compatible MP4 files through unchanged. Copy compatible tracks during remuxing and avoid a second pass over locally saved MP4 files.
- Test NVENC, AMD AMF and Intel Quick Sync with a short local encode. Fall back to software on driver failure. Software encoding uses a faster preset and shares CPU capacity across active jobs.
- Show extraction, download, merge, verification, conversion and finalization separately. Conversion progress and time remaining use FFmpeg timestamps and measured speed.
- Add offline regression tests and an opt-in local pipeline benchmark for developers. The app has no new settings or persistent timing logs.

## [1.0.0](https://github.com/Kufo17/Snatch/releases/tag/v1.0.0) · 2026-12-15

First public release for Windows x64.

### Added

- A tray app that reads the active browser page on demand, with a manual link field when capture is unavailable.
- Automatic MP4, MP3, JPEG and transparent PNG output, with ordered files for a carousel.
- A glass media picker, progress panel, tray menu and settings in English and Ukrainian. A short original chime confirms completion.
- Stable GitHub release checks, notes, SHA-256 verification and an explicit installer launch. Media tools update separately.
- A per-user installer and a portable ZIP with the .NET desktop runtime included.

### Changes from preview builds

- The default shortcut is now **Ctrl + Alt + Shift + D**. Existing custom shortcuts are kept. Older settings cannot distinguish an explicitly reselected old default from an untouched default.
- Settings keep the download folder, naming template, language and sound preference. Destination rules have been retired.
- The queue now runs up to three jobs concurrently, with up to two retries for transient failures. These limits are automatic.
- Compatible H.264 and AAC streams are reused. The image pipeline checks pixel transparency before selecting PNG.
