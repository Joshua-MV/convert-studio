# Security

Convert Studio processes files that may be sensitive, and treats every imported file as **untrusted input**. This document describes the protections that are implemented and tested, the known limitations, and how to report a vulnerability.

> No software is completely secure. The measures below reduce risk; they are not a guarantee. "Tested" below means an automated test in `tests/ConvertStudio.Core.Tests` exercises the behaviour, and those tests pass at the time of writing.

## Threat model

| Threat | Example | Mitigation |
|---|---|---|
| Malicious or malformed media | Crafted file that crashes a decoder | Decoding runs in a separate `ffmpeg.exe` process, never inside the app. Crashes are reported as a failed conversion. |
| Option and protocol injection through file names | A file named `-y concat:evil.mp4` | Paths are passed with the `file:` protocol prefix through `ProcessStartInfo.ArgumentList`. No shell is used and no command string is concatenated. **Tested.** |
| Reference/playlist files | An HLS playlist or `ffconcat` list named `holiday.mp4` that points at other local files or URLs (SSRF, local file disclosure) | `-protocol_whitelist file` on every input, and probe-time refusal of reference formats (hls, dash, concat, ffmetadata, tee, sdp, rtsp…). **Tested** with disguised HLS (http and local) and concat files. |
| Decompression bombs | 60,000 × 60,000 PNG | Images over 16,384 × 16,384 px are refused before decoding. **Tested.** |
| Runaway processes | Encoder hangs on a corrupt file | Stall watchdog kills FFmpeg after 3 minutes without progress (paused time excluded). Probes have 30–60 s hard timeouts. |
| Orphaned processes | App crashes mid-conversion | Every FFmpeg process joins a Windows Job Object with `KILL_ON_JOB_CLOSE`, so Windows ends them when the app exits for any reason. |
| Resource exhaustion | Many simultaneous encodes | Bounded concurrency (automatic: cores/4, max cores/2), encoder thread limits, below-normal process priority. |
| Path traversal / malicious output names | Output base name `..\..\Windows\evil` | Names are sanitised (invalid characters, device names such as `CON`, trailing dots, length) and the final path is verified to lie inside the chosen folder. **Tested.** |
| Overwriting user data | Converting `song.mp3` to MP3 in the same folder | Never overwrites without explicit approval in a dialog; never overwrites the source even with approval; unique names reserved across the queue. **Tested.** |
| Partial output mistaken for a result | Disk full halfway | FFmpeg writes to a temporary `.~cs-<guid>.partial` file; the output is re-probed and validated, then atomically renamed. Failures delete the temp file. **Tested** (cancel, locked destination, truncated source). |
| Unsafe cleanup | Cleanup deleting user files | Cleanup deletes only journal-recorded files whose names match the app's own temp pattern, or files inside the app's private temp folder; never follows reparse points. **Tested.** |
| Tampered engine binaries | Replaced `avcodec-62.dll` (DLL planting) | SHA-256 of every engine binary is compiled into the app and verified before first use; mismatches refuse to run. In MSIX installs the folder is also OS-protected. **Tested.** |
| Executing arbitrary files | "Open file" on a converted `.exe` | Only `ffmpeg.exe`/`ffprobe.exe` from the app folder are ever executed. "Open" launches only known media/report extensions. No codec auto-install. |
| Spreadsheet formula injection | File named `=HYPERLINK(...)` in a CSV report | CSV cells beginning with `= + - @` tab or CR are prefixed with `'`. HTML reports are HTML-encoded. **Tested.** |
| SQL injection via search | Searching for `'; DROP TABLE…` | All SQLite queries are parameterised; `LIKE` wildcards are escaped. **Tested.** |
| Corrupt local data | Damaged `history.db` or `settings.json` | Set aside (renamed `.corrupt-<time>`) and recreated; settings values are clamped and validated. **Tested.** |
| Fake purchases | Editing a file to unlock Premium | No local licence flag exists. Premium comes only from the Microsoft Store licence, re-read after purchase. The development simulator is not compiled into Release builds (`tools/verify-release.ps1`). **Tested.** |
| Duplicate purchases | Double-clicking Buy; buying from two windows; buying again after owning | Only one purchase can be in progress (others return without contacting the Store). No purchase is started when Premium is owned, or when the Store reports it owned on another device (restored instead). The app is single-instance. The Store itself refuses to sell a durable add-on twice. **Tested** (unit: 5 concurrent calls → 1 Store request; UI: double click → 1 request). |
| Premium without paying: misconfigured Store ID | An empty Store ID makes `StartsWith("")` match every add-on the user owns | `PremiumLicenseMatcher` fails closed: empty or placeholder IDs never match, IDs must match exactly or as `ID/SKU`, and only active licences count. **Tested** (11 cases). |
| Premium without paying: unchecked route into the queue | A screen that forgets to check entitlements | The queue re-checks every job against `EntitlementService.CheckRequest` when it starts. A refused job converts nothing and can't be retried for free. **Tested.** |
| Publishing with placeholder IDs | Purchases that never unlock after paying | `tools/package.ps1` refuses to build a Store submission while the manifest identity or Premium Store ID are placeholders. |
| Binary patching | Someone edits the app's code to skip licence checks | Can't be fully prevented by any app that runs on the user's PC; the Store package is signed and installed into a protected folder, which stops casual tampering. This is a known, accepted limit, not something the app claims to stop. |
| Executable search-order hijack | A planted `explorer.exe` in the folder the app was launched from | Explorer and Notepad are started by absolute System32 path, never by bare name. |
| File names in local logs | Exception text like `Could not find file 'D:\Private\x.mp4'` | Every log line is passed through path redaction (drive, UNC and quoted paths become `<path>`). **Tested**, and the UI walkthrough scans the log for leaked names. |
| Two app instances | Second instance cleaning up the first one's in-progress temp files | Single instance via `AppInstance` redirection: a second launch hands its files to the running window and exits. **Tested** in the UI walkthrough. |

## Process execution

- `UseShellExecute = false`, `CreateNoWindow = true`, standard input closed (`-nostdin`), working directory is the app's private temp folder.
- Output is written with `-n` (never overwrite) to a fresh, unique temp path.
- The app runs as the signed-in user (`asInvoker`); it never requests elevation.

## Hardening still to do

- **Fuzzing**: run the probe/convert pipeline against a malformed-media corpus (for example from OSS-Fuzz) before release. Not yet done.
- **Code signing** of the unpackaged development build. Store builds are signed by Microsoft.
- **Static analysis**: enable `dotnet format` security analyzers / CodeQL in CI.
- FFmpeg itself is large native code. Keep it updated with `tools/update-ffmpeg.ps1` and watch FFmpeg security advisories.

## Reporting a vulnerability

Please report security issues privately to the support contact on the Microsoft Store listing, with steps to reproduce. Do not include personal media files; synthetic samples are preferred. We aim to acknowledge reports within 5 working days.
