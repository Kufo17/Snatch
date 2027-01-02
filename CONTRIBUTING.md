# Contributing to Snatch

Use Windows x64, the .NET 10 SDK and PowerShell 7. Follow the build and test commands in [README](README.md). The offline test runner is an executable that returns a nonzero exit code on failure. See [desktop test instructions](docs/TESTING.md) before changing browser capture or window behavior.

Keep contributions focused on the shortcut, media handling, file organization and tray experience. Use the existing provider boundary and keep expensive work off the WPF dispatcher. Every new display string needs a translation in English, Ukrainian and Spanish. Check keyboard navigation and reduced-motion behavior. The original icon artwork is in `build/Birch-original.png`. Run `pwsh -STA -File build/Assets.ps1` to regenerate the nine ICO frames and the app and README PNGs. The moss cutouts, generated birch, sprout and locally edited sound effects are committed assets. No generation service is needed to build Snatch.

For dependency changes, check upstream release notes and licensing, verify the official asset checksum independently, update EngineFeed.cs and THIRD_PARTY_NOTICES.md, and test a clean install plus an interrupted update. Do not commit tools, downloaded media, browser profiles, credentials or machine-specific settings.

A pull request should identify the user-visible change, any added network or filesystem access, automated checks, and actual Windows or browser versions tested. For UI changes include cropped app-only screenshots with personal paths removed. Clearly identify any checks you could not run. See [SECURITY.md](SECURITY.md) for confidential reports.

Contributions to original project code are under the [MIT license](LICENSE). Include the source and terms of any third-party work.
