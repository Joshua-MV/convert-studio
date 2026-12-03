# Microsoft Store listing — Convert Studio

Ready-to-paste text for Partner Center. Everything here matches what the app actually does and what was tested;
please keep it that way when editing (Store policy 10.1 requires listings to be accurate).

## Product name
Convert Studio

## Short description (≤ 100 characters)
Convert and compress video, audio and images privately on your PC. No uploads, no account.

## Description
Convert Studio makes converting and compressing your media simple, fast and private.

Drop in a video, song or photo, choose a format, and convert. Everything happens on your PC. Your files are never uploaded, there's no account to create, and there are no ads.

• Video: MP4, MKV, MOV, WebM, AVI, WMV and MPEG
• Audio: MP3, M4A, AAC, FLAC, WAV, OGG, Opus and WMA, including extracting the soundtrack from a video
• Images: PNG, JPEG, WebP (including animated), AVIF, GIF, BMP and TIFF
• Compression Studio: make files smaller with simple Light, Balanced and Strong settings
• Honest results: real progress, size estimates clearly marked as estimates, and the actual savings when it's done
• Careful by default: never overwrites a file without asking, warns before removing transparency or animation, and keeps aspect ratios intact
• Conversion history so you can find your files again (stored only on your PC, and can be turned off)
• Light and dark themes that follow Windows

Convert Studio Premium (one-time purchase, no subscription) adds:
• Batch conversion: convert as many files as you like at once
• Video encoding on your graphics card (NVIDIA, Intel, AMD): lighter on your PC, and much faster for AV1
• Saved presets for your favourite settings
• Every output format
• Resolution, frame rate, codec, bitrate and sample-rate control
• Target-size compression ("make this video about 8 MB")
• Multiple audio tracks, subtitles and metadata controls
• Image resizing and lossless WebP
• Exportable conversion reports (HTML and CSV)

Convert Studio uses FFmpeg under the LGPLv3. See the app's Settings › About › Licences.

## What's new in this version
First release.

## Features (Partner Center "Product features", up to 20, each ≤ 200 characters)
1. Converts video, audio and images entirely on your PC. Nothing is uploaded.
2. Drag and drop files from File Explorer, or open them with Convert Studio.
3. Simple quality choices: Original, Best, Balanced or Smaller.
4. Compression Studio shows the original size, an estimate, and the real result.
5. Never overwrites existing files without asking.
6. Warns before removing transparency or animation, and lets you choose.
7. Keeps titles, artists, chapters, subtitles and multiple audio tracks where formats allow.
8. Conversion queue with pause, resume, cancel and retry.
9. Private conversion history, which you can clear or turn off.
10. Light and dark themes; keyboard shortcuts.
11. Premium: one-time purchase for batch conversion, graphics-card encoding, presets and advanced controls.

## Search terms (up to 7)
video converter; audio converter; image converter; compress video; mp4 converter; mp3 converter; webp

## Category
Primary: Multimedia design (alternatively Photo & video)

## Privacy policy URL
Host `PRIVACY.md` at a public URL (e.g. a GitHub Pages page or your website) and enter it in
Properties › Privacy policy. Required because the app opens user files.

## Age rating questionnaire (IARC) — suggested answers
- Violence, sexual content, language, controlled substances, gambling: **None**
- Does the app allow users to interact or share content? **No**
- Does the app share the user's location? **No**
- Does the app allow purchases of digital goods? **Yes** (the one-time Premium add-on)
- Does the app contain ads? **No**
Expected rating: suitable for all ages (e.g. IARC 3+ / PEGI 3 / ESRB Everyone).

## Notes for certification (Submission options › Notes for certification)
Convert Studio is a desktop (full-trust) app that converts the user's media files locally using the bundled FFmpeg
(LGPLv3, shipped as unmodified DLLs plus ffmpeg.exe/ffprobe.exe inside the package; runFullTrust is required to run
them). The app makes no network connections of its own; Premium is the durable add-on "premium", verified with
Windows.Services.Store. To test: add any video, audio or image file and choose Convert. No account or test
credentials are needed. Premium features show a "PREMIUM" label and explain how to unlock them.

## Restricted capability justification (runFullTrust)
Convert Studio is a WinUI 3 desktop app; runFullTrust is required for packaged desktop apps and to run the bundled
FFmpeg media engine (ffmpeg.exe / ffprobe.exe) from the app package to convert files locally.

## Add-on: Premium
- Type: Durable · Product ID: `premium` · Lifetime: Forever
- Title: Convert Studio Premium
- Description: Unlock batch conversion, graphics-card encoding, saved presets, every format and advanced controls. One-time purchase, no subscription.
- Price: your choice (the app shows the Store's localised price automatically).

## Screenshots
Capture at 1920×1080 or larger with `tools\capture-window.ps1` while the app shows:
1. Convert page with a few files and output settings (dark theme)
2. Same in light theme
3. Queue with completed conversions showing size savings
4. Compression Studio
5. Premium comparison page
