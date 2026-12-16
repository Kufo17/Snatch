# Video performance in Snatch 1.0.1

## Test system and method

Windows 11 x64, Intel Core i5-9400F (six logical processors), NVIDIA GeForce RTX 2060 SUPER, FFmpeg 9.1 and yt-dlp 2026.12.12. All clips were generated locally with FFmpeg's moving test pattern and a sine wave. The two-minute input repeats a five-second clip. These results describe this PC and these inputs. Video complexity, driver support, storage and network conditions affect results elsewhere.

The first comparison times the production media normalizer from entry to return. It includes input probing, encoder discovery when needed, output writing and verification. Each version received fresh copies of identical source files, checked by SHA-256. Preparing those copies, hashing them and checking quality afterward are outside the timer. The first small transcode includes a cold driver check. Subsequent jobs share its result.

## Post-processing time

Each cell gives median wall time in seconds. The batch row times completion of all three jobs together.

| Input | Runs per build | 1.0.0 | 1.0.1 | Change |
| --- | ---: | ---: | ---: | ---: |
| MP4 H.264 + AAC, 1080p30, 8 s | 5 | 0.085 | 0.092 | 6 ms slower |
| MKV H.264 + AAC, remux only | 5 | 0.282 | 0.290 | 8 ms slower |
| MKV H.264 + Opus, convert audio only | 5 | 0.439 | 0.395 | 10.1% less time |
| VP9 + Opus, 720p24, 5 s | 3 | 1.943 | 0.723 | 62.8% less time |
| AV1 + Opus, 1080p30, 8 s | 3 | 6.348 | 2.643 | 58.4% less time |
| VP9 + Opus, 2160p30, 4 s | 3 | 10.280 | 1.975 | 80.8% less time |
| VP9 + Opus, 720p24, 120 s | 3 | 22.607 | 4.716 | 79.1% less time |
| Three concurrent 1080p30 AV1 clips | 3 | 12.425 | 4.792 | 61.4% less time |

The first two paths already avoided video encoding in 1.0.0. Their small timing differences did not show a speed improvement. The largest savings came from avoiding conversion entirely when stream selection allowed it and using the hardware encoder for incompatible inputs.

## Complete download pipeline

These runs used the same local DASH manifests and media files on both versions. Each manifest offered eight seconds of 720p24 video and separate audio. The first offered AVC/AAC and VP9/Opus, so the chosen tracks could change. The second offered VP9/Opus only. On the first manifest 1.0.0 chose VP9/Opus and 1.0.1 chose AVC/AAC. The baseline harness added the same timing boundaries and yt-dlp progress markers while retaining 1.0.0 format selection and encoding.

Median milliseconds across three runs per case, rounded independently. Engine integrity checks ran once before timing. Extraction includes yt-dlp process startup. Finalization includes yt-dlp teardown, publishing and staging cleanup. Network transfer was over loopback, so internet downloads will vary.

| Phase | Choice, 1.0.0 | Choice, 1.0.1 | VP9 only, 1.0.0 | VP9 only, 1.0.1 |
| --- | ---: | ---: | ---: | ---: |
| Preparation | 3 | 2 | 2 | 2 |
| Extraction | 3,218 | 3,242 | 3,606 | 3,206 |
| Download | 105 | 82 | 99 | 93 |
| Merging | 80 | 73 | 91 | 77 |
| Input and output probes | 178 | 86 | 170 | 172 |
| Encoder selection | Skipped | Skipped | Skipped | 0.29 |
| Conversion | 1,590 | Skipped | 1,538 | 682 |
| Finalization | 481 | 462 | 465 | 461 |
| **Total** | **5,838** | **3,967** | **5,928** | **4,818** |

The first uncached NVENC check in the VP9-only runs took 358 ms. One additional batch of three parallel VP9-only downloads took 8.47 seconds on 1.0.0 and 5.38 seconds on 1.0.1. These batch figures are individual measurements. The repeated post-processing batch above used larger AV1 video.

## Output quality and hardware

The original build used x264 fast, CRF 17 and four encoding threads. The new build selected NVENC p4, VBR CQ 20. SSIM compares the video to its decoded input after frame alignment. Perceived quality also depends on the content and display.

| Input | 1.0.0 SSIM | 1.0.1 SSIM | New file size vs old |
| --- | ---: | ---: | ---: |
| 5 s 720p VP9 | 0.997784 | 0.997968 | +19.6% |
| 8 s 1080p AV1 | 0.997955 | 0.998064 | +29.0% |
| 4 s 4K VP9 | 0.998409 | 0.998920 | +46.5% |
| 120 s 720p VP9 | 0.997795 | 0.997667 | +13.7% |

All 36 measured outputs per build retained the source dimensions, frame count, nominal frame rate and BT.709 matrix. They contained H.264 video and AAC audio in MP4. The direct MP4 matched its input byte for byte. Stream hashes matched for both remuxed tracks and for the H.264 track during audio conversion. Hardware encoding traded larger files for faster processing. The two-minute clip had a small decrease in measured similarity.

A separate 5120 × 720 VP9 test exceeded the working NVENC driver's supported width. Snatch recovered using x264, preserving all 48 frames at 24 fps. AMF and Quick Sync could not initialize on this PC. Their successful hardware paths require testing on suitable devices.

## Repeat a local pipeline check

Use a dedicated copy of a verified Snatch engines directory. Start the [fixture server](../tests/FixtureServer/README.md) and run the following in a second terminal from the repository root.

```powershell
dotnet run --project tests/Snatch.Tests -c Release -- --profile .tools/test-engines
```

The command reports engine verification separately, then times a progressive MP4, a DASH manifest with equivalent H.264 and VP9 tracks, and a VP9-only video choice. It checks for the expected merge and conversion steps, then removes the temporary output. The normal offline test command requires no media tools or server.
