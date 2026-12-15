# Changelog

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
