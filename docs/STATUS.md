# Project status: 24 November 2026

## Development environment (inspected)

| Item | Found |
|---|---|
| OS | Windows 11 (build 26200), x64 |
| CPU / GPU | AMD Ryzen 9 8945HS (8C/16T), Radeon 780M + NVIDIA GeForce RTX 4050 Laptop |
| .NET SDK | 10.0.404 (installed for this project via winget) |
| Windows SDK | 10.0.26100 |
| Windows App Runtime | 1.8 installed; app uses Windows App SDK 2.6.5 (self-contained in dev builds) |
| Visual Studio | Not installed; everything builds with the `dotnet` CLI |
| FFmpeg | n8.1.3 LGPL shared (FFmpeg-Builds), SHA-256 verified |

## Phase report

### Phase 1: research and architecture ✅
- Verified the FFmpeg LGPL build's real encoder list and tested each hardware encoder on this PC (NVENC, AMF and Media Foundation work; D3D12 doesn't, so it isn't used).
- Licensing analysis: LGPL-3 obligations, H.264/HEVC patent constraints (see THIRD_PARTY_LICENSES.md). Architecture in ARCHITECTURE.md.

### Phase 2: visual foundation ✅
- Native WinUI 3 shell: custom title bar, NavigationView, graphite/signal-orange design system (the Claude Design "Direction A" redesign with format cards, filters and before/after totals) with light/dark/high-contrast colour dictionaries, typography and chip selectors.
- Every page was run and inspected via real window captures, and refined: segment sizing, decision prompts moved beside the Convert button, output name shown in the queue, idle buttons disabled, friendly colour and format names, accessible names for list items and icon buttons.

### Phase 3: media engine ✅
- Video (MP4, MKV, MOV, WebM, AVI, WMV, MPEG), audio (MP3, M4A, AAC, FLAC, WAV, OGG, Opus, WMA) and images (PNG/APNG, JPEG, WebP incl. animated, AVIF, GIF, BMP, TIFF), all verified by real conversions.
- Probing, thumbnails, metadata preservation, subtitles, multiple audio tracks, HDR→SDR tone mapping, aspect-ratio-safe scaling, transparency and animation safeguards, size estimates.

### Phase 4: batch processing ✅
- Concurrent queue with automatic concurrency, pause/resume (process suspension), cancel one/all, retry, clear, open file/folder, hardware→software fallback, unique output names, overwrite approval, output validation, crash-safe temp files.

### Phase 5: free and premium ✅ (Store side pending)
- Central `EntitlementService`, embedded free-tier policy, `StoreLicenseProvider` on the official `StoreContext` APIs, Debug-only simulator, Release verification script.
- **Not done:** live Store purchase testing. It needs the Partner Center association and add-on (MICROSOFT_STORE_RELEASE.md §5–6).

### Phase 6: security and optimisation ✅
- Security review: found and fixed (1) playlist/reference-file SSRF and local-file disclosure risk, (2) unlicensed H.264 fallback, (3) screen-reader names. See SECURITY.md.
- Profiled startup, memory and idle CPU (below).

### Phase 7: release preparation ✅ (submission pending)
- MSIX package builds (103 MB x64). Assets, manifest, licences, privacy statement and Store guide are written.
- **Not done:** signing, sideload install, WACK, certification, ARM64 package.

## Test results

**Automated suite: 118 tests, 118 passed, 0 failed** (≈65 s, run after the final code changes).

| Area | Covered |
|---|---|
| Conversions (verified with ffprobe) | MP4→MKV (stream copy), MOV→MP4, downscale aspect, no-upscale, odd dimensions (padded, not stretched), WebM/AVI/WMV/MPEG/MOV codecs, HEVC and AV1, software-only mode, multi-track audio + subtitles to MKV, subtitles → mov_text for MP4, metadata keep/strip, WAV→MP3, FLAC→WAV (exact size), 24-bit WAV, 96 kHz→MP3 resample, M4A/AAC/OGG/Opus/WMA/FLAC, tag preservation, 5.1 downmix, audio extraction from video, PNG→JPEG transparency approval, PNG→WebP alpha, JPEG→WebP compression, PNG/BMP/TIFF/GIF/AVIF, image resize, animated GIF→WebP (12 frames) and →APNG, GIF→JPEG first-frame approval, thumbnails |
| Compression | Smaller output, estimate present, target size within ±35 % |
| Reliability | Zero-byte, random-bytes and text-as-MP3 files, truncated MP4, missing source, Unicode/emoji/dash/percent/ampersand names, existing output (auto-rename), approved overwrite, locked destination, never overwriting the source, cancel (no files left), pause/resume (progress frozen then continuing), 6-file mixed concurrent batch with duplicate names and history |
| Security | `file:` prefix and `-n`, NUL rejection, filter injection via colour, path traversal names, device names, decompression bomb, disguised HLS (http + local), relative concat list, protocol whitelist on every plan, tampered engine hash, CSV/HTML injection, SQL search injection, corrupt DB/settings recovery, temp cleanup never touching other files |
| Licensing | Free-tier gates, purchase success (confirmed by licence re-read), cancelled/network/server errors never unlock, "success" without a confirmed licence doesn't unlock, restore, unavailable provider; Release build contains no simulator |

**Manual UI tests (UI Automation + window captures):** launch, add files via "Open with" arguments, free-tier batch limit message, locked formats, simulated purchase (title badge and nav update), mixed 5-file batch in light theme, transparency decision prompt and approval, real conversions from the Convert button (outputs within estimate, e.g. 9.97 MB vs. ≈7.8–10.1 MB), queue progress and results, history, settings (detected AMD + NVIDIA encoders).

## Full-app test round (24 November 2026, afternoon)

**Automated core suite: 130 tests, 130 passed.**

**UI walkthrough** (`tools/ui-walkthrough.ps1`) drives the Debug app through Windows UI Automation like a user, with real conversions verified by ffprobe, and scans the log afterwards. It covers:
- free-tier limits
- every simulated purchase outcome (cancel, network, server, offline, success, double-click, restore)
- the Video, Audio, Image and Compress pages
- overwrite prompts (Keep both, Replace, Cancel)
- queue pause, resume, cancel, retry, cancel all and clear
- history search, remove and clear
- settings persistence, hardware off, history off, clean-up and licences
- single-instance hand-off
- closing during a conversion
- the log scan (no errors, no file names or paths)

Your settings and history are backed up before the run and restored after it.

**Final result: 74 passed, 0 failed, 0 skipped.** Crash recovery was also checked by hand: after a forced kill mid-conversion, the next launch removed the leftover partial file and left the folder's other 11 files untouched. The Release build was re-verified to contain no purchase-simulator code.

### Problems found and fixed in this round

| # | Problem | Kind | Fix |
|---|---|---|---|
| 1 | A double-click or two windows could open two Store purchase dialogs | Payment | One purchase at a time; no purchase when owned; single instance |
| 2 | Buying on a second PC would start a new purchase instead of restoring | Payment | Ownership re-checked before buying; restored, not charged |
| 3 | A slow Store licence after paying could wrongly report failure | Payment | Licence re-checked with back-off; message says "don't buy again" |
| 4 | Exception messages could write file names and paths to the local log | Privacy | Path redaction on every log line (tested) |
| 5 | Explorer and Notepad were started by bare name (search-order hijack) | Security | Absolute System32 paths |
| 6 | Two app instances could interfere with each other's temp files | Reliability | Single instance; second launch hands files to the running window |
| 7 | Choosing a locked format showed it as selected while another format was used | UI bug | Selection revert deferred so the screen matches what is used |
| 8 | The Advanced settings expander had no accessible name | Accessibility | Named |
| 9 | Target size badly overshot (8 MB → 12.2 MB) | Feature bug | Resolution fitted to the bitrate budget, plus one corrective re-encode; now 7.86 MB for 8 MB, and the user is told |
| 10 | Keyboard shortcuts did nothing until you clicked inside the window | Usability | Focus is placed on navigation when the window activates |
| 11 | Convert could be clicked before the media engine was ready, skipping approval prompts | Usability | Convert waits ("Preparing media engine…") |
| 12 | Unlimited files could be dropped at once | Robustness | Capped at 1,000 per import, with a message |
| 13 | Debug purchase-simulator picker showed the wrong selected outcome | Dev tool | Shows the simulator's real state |
| 14 | "1 file(s) weren't added" | Copy | Proper singular/plural |
| 15 | Fix 10 touched the window during its final close event (logged error) | Reliability | Ignored once closing has started |

### What could not be verified automatically here
- **Drag and drop from Explorer:** UI Automation can't simulate it. Check by hand.
- **A real Microsoft Store charge:** this needs your Partner Center setup.

## Premium changes (24 November 2026, evening)

**Graphics-card encoding is now Premium.** Free conversions use the processor. The setting is `free.hardwareAcceleration` in `entitlement-policy.json`, so it can be switched back without code changes. It's enforced in the queue for every job and mirrored in the preview and Settings.

Measured on this PC (2 minutes of 1080p):

| Format | Graphics card | Processor only |
|---|---|---|
| H.264 | 11–12 s, 11–19 s of processor time | 10 s, ~105 s of processor time |
| AV1 | 10 s | 30 s, ~283 s of processor time |
| HEVC | 10 s | not available without the HEVC Video Extensions |

So the honest benefit is a much lighter load on the PC (cool, quiet, responsive), AV1 about 3× faster, and HEVC on PCs that lack the extension. It is **not** faster for H.264 on a 16-thread processor. The app's wording says only what was measured.

**Saved presets (new Premium feature).** A Presets menu on every converter page can:
- save the current format, quality and advanced settings (and optionally a destination folder) under a name
- apply a saved preset with one click
- delete a saved preset

Presets are stored in `presets.json`, with validated values, unique names, a 50-preset limit, atomic writes and corrupt-file recovery. The setting is `free.savedPresets` in the policy file.

**Testing for these changes:**
- Core suite: **137/137** (7 new tests for presets and the new gates).
- UI walkthrough: **87/87**. New checks: free conversions don't use the graphics card; the locked switch shows Off; Presets asks free users for Premium; Premium unlocks the switch and uses the graphics card; a preset can be saved, applied (format and resolution restored) and deleted.
- Release build re-verified free of simulator code.
- Also fixed along the way: the Debug-only developer section on Settings could fail to build because of a load-order race.

## Store-readiness pass (24 November 2026, night)

**Premium loophole audit.** Every route to Premium without paying was checked; see SECURITY.md. Three gaps were fixed:
1. an empty Store ID would have matched any add-on;
2. the queue trusted its callers;
3. nothing stopped publishing with placeholder IDs.

Binary patching is an accepted, documented limit.

**Results:**
- Core suite **151/151**: 14 new tests for licence matching and the queue gate.
- UI walkthrough **87/87**.
- Release build verified free of simulator code.
- Local test MSIX builds (102.7 MB). It depends on Windows App SDK runtime 2.6.5 or later, which the Store installs automatically.

**Packaged (Store) build tested: 18/18.** With Developer Mode on, `tools/test-packaged.ps1` installs the real MSIX and checks:
- it runs from the package folder with Store identity, and the Release build has no simulator;
- FFmpeg is verified and a real conversion runs inside the package (file chosen through the Windows picker);
- free users don't get graphics-card encoding;
- data goes to the package's private storage;
- uninstalling removes the app and all its data.

It also exercises the **real Microsoft Store purchase API**. With the app not yet linked to Partner Center, the Store never answered. Premium stayed locked, and the user got a message and control back within 45 seconds. A second click couldn't start a second purchase.

Two real problems were found and fixed this way:
1. **Data couldn't be saved in the Store build** on PCs that already had a `%LOCALAPPDATA%\ConvertStudio` folder: MSIX refused the writes and the logger hid the failure. The Store build now uses its own `ApplicationData.LocalFolder`.
2. **A stalled Store left the user stuck on a spinner forever.** The page is now released after 45 s while the purchase keeps running safely in the background.

**Windows App Certification Kit: overall PASS** (run by the owner as administrator). The only flagged item is the optional "Blocked executables" test. It's mostly text-pattern false positives ("cmd", "reg" found inside library files); the app's real launches are FFmpeg from its own package, Explorer, Notepad and opening finished files. It doesn't block certification.

**Package slimmed from 103 MB to 84.6 MB.** The project now references only the Windows App SDK components it uses (WinUI, Foundation, Runtime) instead of the all-in-one package, which bundled unused AI/ML libraries (onnxruntime, DirectML). The click-through passed 87/87 afterwards. The packaged-install test hasn't been rerun since this change because Developer Mode was switched off.

**Not yet done (needs you):**
- The certification kit (`tools/run-wack.ps1`) needs an administrator PowerShell window.
- A live purchase needs the Partner Center steps in MICROSOFT_STORE_RELEASE.md §2 and §5.

### Performance (Release build, this laptop, 3 launches)

| Metric | Result |
|---|---|
| Time to window activated | 1.26 s cold, 0.74–0.75 s warm |
| Working set / private memory at idle | ≈ 176 MB / ≈ 109 MB |
| Idle CPU (10 s sample, after start-up) | 0.01–0.23 % of total CPU |
| Encoder detection (background, after window shown) | ≈ 6 s, doesn't block the UI |
| 20 s 1080p H.264 → MP4 (hardware encoder) | 4 s end to end, including validation |

Not yet measured: multi-GB files, hour-long videos, sustained 50+ file batches, memory over long sessions.

## Known issues and limitations

1. **Drag-and-drop from Explorer is implemented but not automatically tested.** UI Automation can't simulate an OLE drag. It needs a manual check: drag files onto the Convert page and onto another page.
2. **Animated WebP can't be used as a source.** FFmpeg 8.1 can't decode it. The app detects this and says so clearly. Creating animated WebP works.
3. **Photo metadata (EXIF/GPS) isn't carried into converted images.** FFmpeg's image encoders don't copy it. The app tells the user; preservation would need a WIC-based metadata copy step.
4. **Image size estimates aren't shown.** They can't be predicted reliably; the app says "Shown after converting". The real result is shown afterwards.
5. **Pause** uses `NtSuspendProcess` (an undocumented but long-stable Windows API). If it fails, the pause button reports nothing; cancel always works.
6. Free-tier limits (1 file at a time; MP4/WebM video; listed audio and image formats) are **placeholders** for you to tune in `entitlement-policy.json`.
7. Windows notifications were implemented but not observed in testing (unpackaged builds may need the packaged identity).
8. English only; no localisation yet.
9. No "Open with" file-type associations are declared in the manifest yet; command-line paths work.
10. During one automated run the window was found minimised. This wasn't reproduced and the cause is unknown; it's noted in case it reappears.
11. Target-size compression aims for the size and re-encodes once if it overshoots by more than 12 %. Very small targets for long videos still produce low quality, and the app says so.

## Remaining work before release

1. Partner Center: reserve the name, associate identity, create the `premium` durable add-on, set `premiumStoreId`, live purchase test (MICROSOFT_STORE_RELEASE.md).
2. Legal review: LGPL-3 replaceability under MSIX; codec patents (AAC encoder choice).
3. Manual QA: drag-and-drop, Narrator, keyboard-only, Windows 10, N edition, PC without a GPU, high-contrast themes.
4. WACK run on the signed package; certification.
5. Large-file and long-session soak tests; fuzzing with malformed-media corpora.
6. ARM64 package (needs an ARM64 LGPL FFmpeg build).
7. Optional: EXIF preservation via WIC, file-type associations, localisation, settings for AAC encoder (`aac_mf`).
