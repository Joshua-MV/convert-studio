# Architecture

Convert Studio is a native Windows desktop app: **C# / .NET 10 (LTS) / WinUI 3 (Windows App SDK 2.6)**, packaged as **MSIX** for the Microsoft Store. Media processing uses a bundled **LGPL FFmpeg 8.1** build, run as a separate process.

```
┌────────────────────────── ConvertStudio.App (WinUI 3) ──────────────────────────┐
│  Views (XAML)          ViewModels (MVVM, CommunityToolkit)     Services (UI)     │
│  ConvertPage ×5 modes  ConvertViewModel  (one per mode)        NavigationService │
│  QueuePage             QueueViewModel / JobViewModel           DialogService     │
│  HistoryPage           HistoryViewModel                        PickerService     │
│  SettingsPage          SettingsViewModel                       ShellService      │
│  PremiumPage           PremiumViewModel                        ThumbnailService  │
│  MainWindow (shell)                                            Notification/Theme│
│  Themes/Colors.xaml + Styles.xaml (design system)              StoreLicenseProvider
└──────────────────────────────────────┬───────────────────────────────────────────┘
                                       │ (no WinUI types below this line)
┌──────────────────────────── ConvertStudio.Core (.NET) ──────────────────────────┐
│ Media/       MediaInfo, FormatCatalog, SupportedInputs, ImageInspector           │
│ Conversion/  ConversionRequest/Options, ConversionPlanner (video/audio/image),   │
│              ConversionPlan, PlanNotice, SizeEstimate                            │
│ Engine/      IMediaEngine ← FfmpegEngine, ToolProcess, ProbeParser,              │
│              ProgressParser, EncoderSupport, ErrorClassifier                     │
│ Queue/       ConversionQueue, ConversionJob                                      │
│ Files/       OutputPathResolver, TempFileManager, FileNames                      │
│ History/     HistoryStore (SQLite)      Settings/  SettingsStore (JSON)          │
│ Licensing/   EntitlementService, EntitlementPolicy, ILicenseProvider             │
│ Reports/     ReportExporter (CSV/HTML)  Logging/   AppLog                        │
│ Platform/    ProcessJob (Job Object), ProcessSuspension                          │
└──────────────────────────────────────┬───────────────────────────────────────────┘
                                       │ ProcessStartInfo.ArgumentList
                              ffmpeg.exe / ffprobe.exe (LGPL, separate DLLs)
```

## Projects

| Project | Target | Purpose |
|---|---|---|
| `src/ConvertStudio.Core` | `net10.0-windows10.0.19041.0` | All logic: planning, engine, queue, storage, licensing. No UI dependency, so it is fully unit-testable. |
| `src/ConvertStudio.App` | `net10.0-windows10.0.26100.0`, WinUI 3 | UI, view models, Windows integrations (pickers, Store, notifications), MSIX packaging. |
| `tests/ConvertStudio.Core.Tests` | xUnit v3 | 118 unit and integration tests. Integration tests generate synthetic media with the bundled FFmpeg and verify every output with ffprobe. |

## Key design decisions

**FFmpeg as a separate process, behind `IMediaEngine`.** Crashes in native decoders can't take down the UI. Licensing stays clean (LGPL, dynamic, unmodified). The engine can be upgraded (`tools/update-ffmpeg.ps1`) or replaced without touching the planner or UI. FFmpeg also handles images (PNG, JPEG, WebP, AVIF, TIFF, GIF, BMP), so ImageMagick isn't needed and the attack surface and package size stay smaller.

**Planner → plan → engine.** `ConversionPlanner` is a pure function from a `ConversionRequest` (friendly choices such as format, "Balanced" and "max 1080p") to a `ConversionPlan`. A plan holds the exact argument list, the user-facing `PlanNotice`s, an honest `SizeEstimate`, and a settings summary. The UI calls the same planner to *preview* notices and estimates live before converting. Notices with `RequiresConfirmation`, such as transparency loss for JPEG or keeping only the first frame of an animation, block the conversion until the user approves.

**Quality model.** Presets map to bits-per-pixel targets scaled by codec efficiency, capped so a re-encode never plans more bitrate than the source has. "Original" stream-copies (remuxes) whenever the container allows it, which is lossless and fast. VP9 and software AV1 use constant-quality (CRF). The target-size mode computes the bitrate from the duration.

**Encoder selection.** Hardware encoders (NVENC → Quick Sync → AMF) are used only after a one-time functional test encode on this PC succeeds, and only when hardware acceleration is enabled. A failed hardware encode retries automatically in software. H.264/HEVC are restricted to patent-licensed encoders (Media Foundation or GPU vendor); see THIRD_PARTY_LICENSES.md.

**Job lifecycle (ConversionQueue).** Plan → reserve a unique output name → FFmpeg writes `.~cs-<guid>.partial` in the destination folder → re-probe the output to validate it → atomic rename → history row. Any failure deletes the temp file. Progress comes only from FFmpeg's `-progress` output against the probed duration. When the duration is unknown, the UI shows an indeterminate bar. Pause suspends the FFmpeg process (`NtSuspendProcess`), cancel kills its process tree, and the Job Object guarantees cleanup if the app dies.

**Threading.** The queue and engine run on the thread pool. Each `ConversionJob` raises `Changed` on worker threads, and `JobViewModel` coalesces these updates onto the UI `DispatcherQueue` at low priority. The UI thread never waits on I/O or processes.

**Entitlements.** `EntitlementService` is the single gate (formats, presets, batch size, advanced options), checked again just before queueing. Free-tier limits live in an embedded `entitlement-policy.json`. That file is configuration only, and premium status can only come from an `ILicenseProvider`:
- `StoreLicenseProvider` (MSIX builds): `StoreContext.GetAppLicenseAsync` / `RequestPurchaseAsync`.
- `DevelopmentLicenseProvider` (Debug builds only, `#if DEV_LICENSING`): simulated outcomes for UI testing.
- `UnavailableLicenseProvider`: unpackaged Release builds have no Store identity, so they stay free with an explanation.

**Storage.** Settings are JSON (validated and clamped, atomic write). History is SQLite (parameterised queries, WAL, integrity check, corruption recovery, 5,000-row cap). Both live in `%LOCALAPPDATA%\ConvertStudio`, which MSIX virtualises per package, so uninstall is clean.

**Design system.** `Themes/Colors.xaml` is generated from the token table in `tools/gen-colors.js`: graphite and paper neutrals, one signal-orange accent (#C2401C light, #FF6B3D dark), light/dark/high-contrast dictionaries, and system accent overrides so stock controls match. `Themes/Styles.xaml` defines typography (Segoe UI Variable), cards, buttons, the PREMIUM pill, decision cards, format cards, chips, text tabs and the segmented control; the selectors are GridView/ListView-based for keyboard and screen-reader support. The app mark (an open ring with an orange square in its gap) lives in `design/logo.svg`; `tools/gen-icons.ps1` draws it into every MSIX asset and `AppIcon.ico`.

## Development tools

| Script | Purpose |
|---|---|
| `tools/update-ffmpeg.ps1` | Download, checksum-verify and install the LGPL FFmpeg build; write the integrity manifest. `-ManifestOnly` regenerates the hashes. |
| `tools/verify-release.ps1` | Build Release and prove no development purchase code is present. |
| `tools/package.ps1` | Verify, then produce the Store MSIX in `artifacts/msix`. |
| `tools/capture-window.ps1` | Screenshot the running app (UI review). |
| `tools/ui.ps1` | Drive the app through UI Automation (UI testing). |
| `tools/gen-colors.js` | Regenerate the theme colour dictionary. |

Debug-only command-line switches (compiled out of Release): `--page=<tag>`, `--light`, `--dev-purchase`. In all builds, file paths on the command line are added to the Convert page (for "Open with").
