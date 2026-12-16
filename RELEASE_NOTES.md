## Snatch 1.0.1 for Windows x64

Faster video processing, with the same shortcut and automatic MP4 output.

- Snatch prefers H.264 and AAC when the source offers equivalent choices. Higher resolution and frame rate still take priority.
- Compatible MP4 files pass through unchanged. Remuxing copies compatible tracks without re-encoding.
- Snatch tests NVIDIA NVENC, AMD AMF and Intel Quick Sync automatically. A failed hardware encode falls back to software. Hardware encoding may produce larger files.
- Progress now separates downloading, merging, conversion and finalization. Conversion shows an estimate of time remaining when available.

On an RTX 2060 SUPER, median post-processing for a two-minute 720p VP9 test clip fell from 22.61 to 4.72 seconds. Results vary with hardware and source. See the [benchmark report](https://github.com/Kufo17/Snatch/blob/v1.0.1/docs/PERFORMANCE.md) for the full comparison.

### Update

In Settings → About Snatch, choose **Check for updates**, then **Download update** and **Run installer**. For a portable copy, close Snatch, extract the new ZIP and keep your Data folder.

The installer and portable ZIP are unsigned. Verify manual downloads against **SHA256SUMS.txt**. Existing preferences and saved media carry over.
