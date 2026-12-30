# Security and privacy

## Report a problem

Use private vulnerability reporting on [the Snatch repository](https://github.com/Kufo17/Snatch/security) if available. Otherwise contact the distributor privately for a secure channel. Include the Windows build, Snatch and tool versions, expected behavior and a minimal example using public or generated media. Keep private links, tokens, account data, dumps and exploit details out of public issues.

## Browser and network access

Snatch reads the foreground browser when you press the configured shortcut. It first tries Windows UI Automation. A fallback can send Ctrl+L and then Ctrl+C in a recognized browser address field. An empty clipboard or plain Unicode text up to 1 MiB can be restored when ownership and input checks permit. Other formats block the copy. Windows clipboard history or clipboard managers may retain a copied link. See [browser capture](docs/BROWSERS.md).

Snatch keeps no persistent download history. Active and retryable jobs hold their source URLs in memory. An extractor's command line can expose the URL to other software with appropriate local access. Media requests contact source sites, media hosts and services used by extractors. Redirects or embedded references can reach other hosts, including private network resources.

Snatch has no analytics service, account system or automatic browser credential import. It does not bypass DRM, login requirements or paywalls. Only download media you have permission to save.

## Local storage

Installed builds use `%LOCALAPPDATA%\Snatch`. Portable builds use the adjacent `Data` directory. Keep both the app and its data in trusted folders writable only by your account and trusted administrators. A process that can replace the app, tools or local manifests can compromise the installation.

- Settings include the shortcut, language, sound preference, destination and naming template. Startup uses the current user's Run entry named Snatch.
- Error logs contain timestamps, fixed categories and numeric codes. They rotate at about 32 KiB with one previous file. Snatch excludes raw tool output, filenames and URLs from its logs.
- The updates directory stores the check time, status, public release information and any installer you explicitly download. A cached response alone cannot authorize execution.
- A crash may leave hidden staging files inside the destination. Check for active jobs before removing incomplete files.

## Media processing

Snatch accepts HTTP and HTTPS URLs without embedded credentials. It launches verified tools as the current user with absolute executable paths and structured arguments. The tools have network and filesystem access and run without a sandbox. Keep Windows and media tools current.

Local FFmpeg and FFprobe conversion steps restrict input protocols and formats. Snatch validates streams and destination paths before publishing. These checks cannot guarantee a file is safe to open. Snatch never launches downloaded media.

## Updating safely

**Application.** Startup checks the [official stable release](https://github.com/Kufo17/Snatch/releases/latest) through GitHub's public API with a 24-hour cooldown. Settings → ⋯ → About Snatch → Check for updates requests a fresh check subject to rate limits. Downloading and running the installer require separate actions. Snatch checks the installer size and SHA-256 against GitHub's asset digest or the tagged release's SHA256SUMS.txt. It rechecks the file before launch and waits for active jobs and tool updates to finish before allowing installation.

**Media tools.** First-run setup uses pinned HTTPS package URLs and SHA-256 digests. Settings → ⋯ → About Snatch → Update media tools checks upstream releases separately. Setup and updates contact GitHub, Codeberg and their distribution hosts. See [third-party notices](THIRD_PARTY_NOTICES.md).

The Windows build is unsigned. Checksums detect corruption and mismatches. Trust still depends on the publishers, their accounts and distribution services. If you suspect tampering, exit Snatch, preserve your media separately and replace the installation and its tools from trusted sources.
