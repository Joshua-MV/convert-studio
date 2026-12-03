# Convert Studio privacy statement

_Last updated: 24 November 2026. Applies to Convert Studio 1.0._

Convert Studio converts and compresses your files **on your PC**. It was designed so that your media never has to leave your device.

## What Convert Studio does not do

- It does **not upload** your files anywhere. All conversion happens locally with the bundled media engine (FFmpeg).
- It has **no account**, sign-in, or registration.
- It contains **no advertising** and no advertising SDKs.
- It contains **no analytics or telemetry** SDKs, and sends no usage data, file names, file paths, or file contents to us or anyone else.
- It does not include any AI or cloud-processing service.

## Network use

Convert Studio itself makes no network connections. The only network activity related to the app is performed by **Windows and the Microsoft Store**:

| What | Why | Who handles it |
|---|---|---|
| Checking whether you own Premium | To unlock paid features | Microsoft Store (`Windows.Services.Store` API). Windows caches the licence so it keeps working offline. |
| Buying Premium | One-time purchase | Microsoft Store. Convert Studio never sees your payment details. |
| App updates | Keeping the app current | Microsoft Store |

These are governed by the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement).

The media engine is prevented from opening network addresses: every file is opened with FFmpeg's `-protocol_whitelist file` option, and playlists or link files that refer to other locations are refused. See [SECURITY.md](SECURITY.md).

## Data stored on your PC

All of the following is stored only in your Windows user profile, in the app's private storage: the package's `LocalState` folder when installed from the Microsoft Store (`%LOCALAPPDATA%\Packages\<app>\LocalState`), or `%LOCALAPPDATA%\ConvertStudio` for development builds. Uninstalling the Store app removes it (verified).

| Data | Contents | Purpose | How to remove |
|---|---|---|---|
| Settings (`settings.json`) | Theme, default formats and quality, default output folder, performance options | Remember your preferences | Reset in Settings, or uninstall |
| Saved presets (`presets.json`, Premium) | Preset names and output settings (formats, quality, sizes); optionally a destination **folder path** you chose | Re-apply your favourite settings | Presets › Delete a preset, or uninstall |
| Conversion history (`history.db`) | Source and output file **names and folder paths**, formats, sizes, date, status, a short settings summary | Let you find and reopen converted files | Settings › Clear, History › Clear history, or turn history off |
| Thumbnails (`Temp\`) | Small preview images of files you add | Show previews in the app | Deleted when you quit; Settings › Clean now |
| Temporary output files | Partially converted files while a conversion runs (in the destination folder, named `.~cs-….partial`) | Never presenting an unfinished file as finished | Removed automatically after each conversion; leftovers from crashes are removed at next start |
| Diagnostic log (`Logs\`) | Timestamps, job IDs, error categories, engine version. Your profile path is redacted, and file names are not logged. | Troubleshooting | Deleted automatically after 7 days |

History **never contains file contents**. You can turn history off in Settings; while off, nothing new is recorded.

## Your files

Convert Studio can only read files that you add yourself, by browsing, dragging and dropping, or "Open with". It writes only to the destination you choose, and **never overwrites an existing file** without asking you first. It never modifies or deletes your original files.

## Children

Convert Studio does not collect personal information from anyone, including children.

## Changes and contact

If this statement changes, the new version will ship with the app update. Questions: use the support contact listed on the app's Microsoft Store page.
