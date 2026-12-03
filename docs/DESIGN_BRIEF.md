# Convert Studio: complete design brief

> **Note (implemented):** this brief describes the app *before* the redesign. The shipped UI now follows the Claude Design file "Convert Studio — UI redesign & logo" (Direction A plus format cards, filters and the before/after total from Direction B). Tokens live in `tools/gen-colors.js`; the mark in `design/logo.svg`.


Use this to redesign the whole UI. It describes **what the app is, every screen, every element and state, every
message, the rules the design must keep, and the current visual system**. Everything here reflects the real,
working app (Windows desktop, WinUI 3).

Reference screenshots (1920×1080): `artifacts/screenshots/01-convert-dark.png`, `02-queue-results.png`,
`03-compression-studio.png`, `04-convert-light.png`.

---

## 1. Product in one paragraph

Convert Studio is a premium **native Windows desktop app** that converts and compresses **video, audio and
images entirely on the user's PC**. Nothing is uploaded, there's no account and no ads. A useful free tier plus a
**one-time "Premium" purchase** through the Microsoft Store (no subscription). Its promise: *professional-quality
conversion that feels effortless and honest*. Typical job: drop files → pick a format → pick quality → Convert.

**Audience:** ordinary people (no technical knowledge) first; power users get optional advanced controls.

**Brand words:** calm, premium, precise, trustworthy, private, quiet confidence. Think macOS utilities, Linear,
Raycast, Windows 11. Not: neon, rainbow/AI gradients, busy dashboards, heavy glass, loud colours.

---

## 2. Hard constraints for the redesign

- **Platform:** Windows 10 (19041+) and 11 desktop app built with **WinUI 3**. Designs must be buildable with WinUI
  controls and XAML: NavigationView, GridView/ListView, ComboBox, ToggleSwitch, NumberBox, Slider, Expander,
  InfoBar, ProgressBar/ProgressRing, ContentDialog, MenuFlyout, DropDownButton, AutoSuggestBox and custom templates.
- **Window:** resizable; default ~1320×860, **minimum 900×620**. Must work from 900 px wide up to 4K. Uses
  Windows 11 **Mica** backdrop and a **custom title bar** (48 px tall) with system caption buttons (min/max/close)
  at top right.
- **Fonts/icons:** Segoe UI Variable (Display for titles, Text for body) and **Segoe Fluent Icons**. No custom
  web fonts.
- **Themes:** Light, Dark and **High Contrast** (Windows accessibility) are all required. The user can pick
  Light / Dark / "Use Windows setting".
- **Accessibility:** full keyboard navigation, visible focus, screen-reader names for every control, text
  contrast ≥ 4.5:1, never colour-only meaning.
- **Honesty rules (product requirements, the design must preserve them):**
  1. Never show fake or invented progress. Show a determinate % only when real; otherwise indeterminate.
  2. Size predictions are always labelled **estimates** (shown as a range, e.g. "≈ 7.8 MB – 10.1 MB"); the
     actual result is shown after.
  3. Never overwrite a file silently: a dialog asks.
  4. Never silently remove transparency or animation: the user must approve (a blocking decision).
  5. Quality loss is disclosed ("Video will be re-encoded…").
  6. Premium is clearly labelled; free users are never tricked. Nothing looks unlocked when it isn't.

---

## 3. Information architecture

Left navigation (NavigationView, 220 px expanded; collapses to icons below ~1100 px; to a hamburger below 900 px):

| Item | Icon (Segoe Fluent) | Shortcut | Purpose |
|---|---|---|---|
| **Convert** (home) | Switch / two arrows | Ctrl+1 | Any file type; quickest path |
| — separator — | | | |
| **Video** | Video camera | Ctrl+2 | Video converter with video options |
| **Audio** | Music note | Ctrl+3 | Audio converter; also extracts sound from videos |
| **Image** | Photo | Ctrl+4 | Image converter |
| **Compress** | Shrink arrows | Ctrl+5 | Compression Studio |
| — separator — | | | |
| **Queue** | Bulleted list + **numeric badge** (active jobs) | Ctrl+6 | Running/finished conversions |
| **History** | Clock | Ctrl+7 | Past conversions |
| *(footer)* **Get Premium** / **Premium** (after buying) | Star | | Upgrade page |
| *(footer)* **Settings** | Gear | | Preferences |

Title bar: app icon (copper ⇄ arrows on graphite) + "Convert Studio" + a small **PREMIUM** pill once purchased.

Global behaviours:
- **Drag and drop** files from Explorer onto any page (lands in the current converter, or Convert).
- **Ctrl+O** add files · **Ctrl+Enter** start conversion · **Delete** removes selected files from the list.
- **"Open with Convert Studio"** from Explorer passes files into the running window (single-instance app).
- Closing while conversions run → confirmation dialog.

---

## 4. Screens

### 4.1 Converter workspace (Convert, Video, Audio, Image, Compress)
One layout, five modes. Two columns: **files on the left (flexible)**, **output panel on the right (~372 px)**.

**Header (left column top)**
- Page title + one-line subtitle per mode:
  - Convert: "Add videos, music or images, choose a format, and convert."
  - Video: "Change format, resolution and quality. Your files never leave this PC."
  - Audio: "Convert music and recordings, or extract the soundtrack from a video."
  - Image: "Convert, resize and compress images, with transparency handled carefully."
  - Compression Studio: "Make videos, music and images smaller while keeping them looking and sounding good."
- **Add files** button (when files exist).

**Message bar** (warning InfoBar, dismissible), e.g. import problems or Premium limits, with a **See Premium** action
when relevant. Examples:
- "The free version converts one file at a time, so 1 file wasn't added. Premium unlocks batch conversion."
- "3 items weren't added: • notes.txt: not a supported file type • clip.mp4: The file appears to be damaged…"
- "MKV output is part of Premium. Premium is a one-time purchase."

**Empty state** (no files):
- Large drop zone (dashed outline, ~300 px tall) with an upload icon in a soft accent circle.
- Title per mode ("Drop files here to convert", "Drop videos here", "Drop audio or video files here",
  "Drop images here", "Drop files to compress"), a hint line listing formats, a **Browse files** primary button,
  "or press Ctrl+O".
- Convert page only: **Recent conversions** card below (up to 4 rows: output name, "MP4 → MKV", Open, Show in
  folder) + "View history" link.
- Drag-over state: an accent overlay "Release to add".

**File list** (when files exist): header "4 files · 27.1 MB" + "Clear all".
Each row:
- Thumbnail 64×44 (real frame for video/image; music-note icon for audio)
- File name (bold, truncates); metadata line, e.g. "1920×1080 · 0:20 · 30 fps · H.264 · 14.2 MB",
  "0:30 · FLAC · 48 kHz · Stereo · 401 KB", "800×600 · PNG · Transparency · 3 KB", "Animated, 12 frames"
- Right side: target "→ MP4" (accent) and per-file estimate "≈ 7.8 MB – 10.1 MB" (or none for images)
- Warning line (amber) when the file needs a decision: "Needs your decision: JPEG doesn't support transparency"
- Error line (red) when the file can't be converted with current settings
- Remove (×) button; right-click menu "Remove from list"; multi-select + Delete

**Output panel (right column), top to bottom**
1. "OUTPUT" overline + **Presets** dropdown button (Premium; shows PREMIUM pill when locked). Menu: list of saved
   presets (click to apply) · "Save current settings as a preset…" · "Delete a preset ›". Status line under it:
   "Saved 'Phone video'." / "Applied 'Phone video'."
2. **Format** chips, one group per media type present (Convert page can show Video, Audio and Image groups at
   once). Chips are single-select "radio" tiles in a wrapping grid, 4 per row. Locked (Premium) chips show a small
   lock and, when chosen by a free user, bounce back with the Premium message.
   - Video: MP4, MKV, MOV, WebM, AVI, WMV, MPEG
   - Audio: MP3, M4A, AAC, FLAC, WAV, OGG, Opus, WMA
   - Image: PNG, JPEG, WebP, AVIF, GIF, BMP, TIFF
   - Compress page offers a short list: Video MP4/WebM/MKV · Audio MP3/M4A/Opus/OGG · Image WebP/JPEG/AVIF/PNG
   - Free formats: MP4, WebM · MP3, M4A, WAV, FLAC, OGG · PNG, JPEG, WebP, BMP
   - Each chip has a tooltip description (e.g. MP4 "Plays almost everywhere. The best default.")
3. **Quality** segmented control (4 segments): **Original · Best · Balanced · Smaller**, with a hint line under it
   (e.g. "Great quality at a sensible size."). Compress page uses **Light · Balanced · Strong** and the title
   "Compression". A note appears when advanced custom values override the preset.
4. **Save to**: dropdown button showing "Same folder as each original" or a chosen folder path; menu: "Same folder
   as each original", "Choose a folder…". Caption: "Existing files are never replaced without asking."
5. **Target size for videos** (Compress page only; Premium): number box "Optional, in MB" + caption about
   aiming close but not guaranteeing.
6. **Notices** (InfoBars, informational/warning/success), e.g.:
   - "No quality loss": streams copied unchanged
   - "Video will be re-encoded"
   - "MP3 is a lossy format" / "FLAC keeps everything… but can't restore detail…"
   - "Only the first audio track is kept"
   - "Some subtitles can't be kept"
   - "Surround sound becomes stereo"
   - "HDR will be converted to standard range"
   - "Resolution kept" (never upscales)
   - "Resized to 480p to fit 8.0 MB" (target size)
   - "Photo details are not copied" (EXIF/GPS)
   - "Limited to 256 colours" (GIF)
   - "Fill transparent areas with [White ▾]" (colour picker: White, Black, Light grey) once flattening is approved
7. **Advanced settings** expander (PREMIUM pill when locked; for free users it shows an InfoBar "Part of Premium …
   See Premium" and the controls appear disabled/dimmed). Sections:
   - Video: Resolution (Original, 4K, 1440p, 1080p, 720p, 480p, 360p) · Frame rate (Original, 60, 30, 25, 24) ·
     Video codec (Automatic or the format's codecs) · Video bitrate kbps · Audio codec · Audio tracks (First, All,
     None) · Subtitles toggle (Keep / Remove)
   - Audio: Bitrate (Automatic, 320…64 kbps) · Sample rate · Channels (Original, Stereo, Mono) · Bit depth (WAV)
   - Image: Max width / Max height · Custom quality toggle + 1–100 slider · Lossless WebP toggle
   - Metadata toggle: "Keep titles, artists, dates and chapters" / "Remove metadata"

**Footer of the output panel (always visible)**
- Original size (left) and **Estimated output** (right) e.g. "≈ 7.8 MB – 10.1 MB", or "Shown after converting"
  when unpredictable; a bar comparing estimate to original; "About 37% smaller · Estimated. The final size depends
  on the content."
- Settings summary line, e.g. "H.264 (hardware) · 1920×1080 · 3.7 Mbps · AAC 69 kbps"
- **Blocking decisions** appear here, right above the button, as warning InfoBars with an action:
  - "JPEG doesn't support transparency … [Fill with background]"
  - "Only the first frame will be saved … [Keep first frame only]"
- **Primary button**: "Convert" / "Convert 4 files" / "Compress" / "Compress 2 files" / disabled
  "Preparing media engine…" for ~2–6 s after launch. Disabled until all blocking decisions are made.

**Overwrite dialog** (when a file with the output name exists):
Title "A file with this name already exists" (or "3 files already exist"); list of names; text "Keep both adds a
number to the new file's name. Replace overwrites the existing file once the conversion succeeds." Buttons:
**Keep both** (default) · **Replace** · **Cancel**.

**Save preset dialog**: title "Save preset", explanation, text field "Preset name" (max 60), Save (disabled until
typed) / Cancel. "Replace preset?" confirm if the name exists. "Delete preset?" confirm.

### 4.2 Queue
- Title "Queue", subtitle "Conversions run in the background at low priority, so you can keep working."
- Header buttons: **Pause all / Resume all**, **Cancel all** (confirm dialog), **Clear finished**.
- Overall card: "2 of 5 done · 1 failed" / "All 5 done" + overall progress bar + "Retry failed" link (only when
  something failed).
- Job cards (newest first), each:
  - thumbnail · file name · route line "MOV → MP4 · saved as Interview take 3.mp4"
  - status text: Waiting / Preparing / 42% / Converting / Paused / Checking result / Done / Failed / Cancelled
  - icon buttons by state: Pause, Resume, Cancel, Retry, Open file, Show in folder
  - progress bar (determinate, indeterminate, or paused style)
  - detail line while running: "0:12 elapsed · about 0:20 left · 2.1× speed · H.264 (hardware) · 720p · 1.7 Mbps"
  - result line when done (green check): "12.3 MB → 2.2 MB · saved 10.1 MB (82%) · 0:01"; target-size jobs add
    "target 8.0 MB" or "1.2 MB over your 8.0 MB target"
  - failure (red): title + plain-language message + "Details" link → error dialog with expandable "Technical
    details" (monospace)
  - right-click menu: Open file, Show in folder, Retry, Cancel, Remove from list
- Empty state: icon, "Nothing in the queue", "Files you convert appear here with live progress. Go to Convert to
  add some.", **Go to Convert**.
- Nav badge shows active job count. A Windows notification appears when all jobs finish while the app is in the
  background.

### 4.3 History
- Title "History", subtitle "A private list of your conversions, stored only on this PC. It never contains the
  files themselves."
- Buttons: **Export report ▾** (HTML / CSV; Premium pill when locked), **Clear history** (confirm dialog:
  "Your converted files are not deleted.")
- Search box "Search by file name" + summary "15 conversions · 19.8 MB saved in total".
- Info banner when history is turned off: "History is turned off. New conversions aren't being recorded.
  [Settings]".
- Rows: status icon (✓ green / ⚠ red) · output name + "from source name" · "MP4 → MKV" + status · "14.2 MB →
  9.5 MB · −33%" + relative time ("Just now", "Today, 3:16 PM") · Open, Show in folder, Remove buttons;
  right-click menu.
- Empty: "No conversions yet / Finished conversions are listed here so you can find your files again."

### 4.4 Settings
Grouped cards with rows (title, explanation, control on the right):
- **Appearance:** Theme (Use Windows setting / Light / Dark)
- **Output:** Default destination (Choose folder…, Reset) · Video/Audio/Image defaults (format + quality each)
- **Performance:** Simultaneous conversions (Automatic (3), 1…N at a time) · **Hardware acceleration** toggle
  (Premium pill; for free users disabled and shown **Off**, explanation: "Part of Premium. Encodes video on your
  graphics card, so your PC stays cool and responsive… Free conversions use the processor instead." plus detected
  GPUs: "AMD and NVIDIA graphics encoder available for H.264, HEVC, AV1.")
- **Privacy and storage:** lock icon + "Your files stay on this PC" statement + "Read the privacy statement" link ·
  Conversion history toggle + Clear · Preview thumbnails toggle · Clean up temporary files at start-up toggle +
  "Clean now" (result text) · Notify when conversions finish toggle
- **Licence:** "Free version" / "Premium. Thank you for your support." + Restore purchase + See Premium
- **About:** app logo, "Convert Studio", version, "Media engine: FFmpeg n8.1.3 (LGPL build)", Licences, Logs
- (Debug builds only: a developer section; not part of the product design.)

### 4.5 Premium
- Title "Convert Studio Premium"; subtitle "Pay once, keep it forever. No subscription, no account, no advertising.
  Your purchase is linked to your Microsoft account and restores automatically on your other PCs."
- Purchase card: star icon + "Unlock everything, once" (or "Premium is active"), price line "₹XXX, one-time
  purchase" (localised from the Store), **Restore purchase** + **Unlock Premium** (primary), busy spinner, and
  a result InfoBar:
  - Success: "Thank you! Premium is now unlocked."
  - Cancelled: "The purchase was cancelled. You haven't been charged."
  - Network: "The Microsoft Store couldn't be reached. Check your connection and try again."
  - Store error: "The Microsoft Store had a problem completing the purchase. Please try again later."
  - Slow Store (after 45 s): "Still waiting for the Microsoft Store… You can't be charged twice: Premium unlocks
    automatically once the Store confirms the purchase."
  - Already owned: "You already own Premium… Nothing was charged."
- Comparison table (Feature · FREE · PREMIUM):
  Convert video, audio and images ✓/✓ · Quality presets ✓/✓ · Conversion history ✓/✓ · Files per conversion "One
  at a time"/"Unlimited batches" · Video encoding on your graphics card "Processor only"/"Lighter on your PC; AV1
  much faster" · Saved presets —/✓ · Output formats "Most popular"/"All formats" · Resolution, frame rate and codec
  control —/✓ · Target-size compression —/✓ · Custom bitrate, sample rate and quality —/✓ · Multiple audio tracks
  and subtitles —/✓ · Metadata controls —/✓ · Image resizing and lossless WebP —/✓ · Exportable conversion reports —/✓
- Footnote: "Purchases are handled entirely by the Microsoft Store. Convert Studio never sees your payment details.
  Refunds follow Microsoft Store policy."

### 4.6 Dialogs (all ContentDialog)
Overwrite (above) · Save/replace/delete preset · Cancel all conversions? · Clear conversion history? · Conversions
are still running (on close: "Quit and cancel" / "Cancel") · Error dialog (title, plain message, expandable
technical details) · Destination unavailable.

---

## 5. Key flows to design

1. **First conversion (free):** empty Convert → drop a video → format MP4 preselected, Balanced → Convert → Queue
   with live progress → Done with savings → Open / Show in folder.
2. **Batch attempt (free):** drop 5 files → 1 added + Premium message → See Premium.
3. **Transparent PNG → JPEG:** decision appears above Convert → "Fill with background" → colour choice → Convert.
4. **Compression with target size (Premium):** Compress → drop long video → enter 8 MB → notice "Resized to 480p
   to fit 8.0 MB" → result shows "target 8.0 MB".
5. **Upgrade:** Premium page → Unlock Premium → Microsoft Store dialog → success → nav changes to "Premium", title
   bar shows PREMIUM pill, locks disappear everywhere.
6. **Presets (Premium):** set MKV + 720p → Presets → Save… "Phone video" → later Presets → Phone video → applied.
7. **Failure:** a damaged file → "The file appears to be damaged" with Details.

---

## 6. Current visual system (to evolve, not necessarily keep)

**Palette** (single restrained copper accent on warm graphite neutrals):

| Token | Light | Dark |
|---|---|---|
| Accent | #B05A2C | #E28A58 |
| Accent hover / pressed | #9C4F26 / #87441F | #E99A6D / #D17A49 |
| Accent subtle (selected chip bg) | #F6E9E1 | #3A2A21 |
| Background | #F5F4F1 | #151413 |
| Layer (content area) | #FBFAF8 | #1B1A19 |
| Surface (cards, right panel) | #FFFFFF | #232220 |
| Surface hover / subtle | #F7F6F3 / #F1EFEB | #2A2826 / #1F1E1C |
| Border / strong | #E5E2DC / #D3CFC8 | #33302D / #45423E |
| Text primary / secondary / tertiary | #1D1C1A / #66625C / #98938C | #F1EFEC / #A9A49D / #77726B |
| Success / Warning / Danger | #3F7A4E / #9A6A12 / #A8392B | #7DB88C / #D9A649 / #E07A6B |

(Source of truth: `tools/gen-colors.js` → `src/ConvertStudio.App/Themes/Colors.xaml`. System accent colours are
overridden so built-in controls match.)

**Type:** Page title 26 semibold (Segoe UI Variable Display) · Section title 14 semibold · Body 14 · Secondary
13 · Caption 12 · Overline 12 semibold, letter-spaced ("OUTPUT").

**Shape and spacing:** cards radius 8, chips/buttons radius 6, 1 px borders, almost no shadows; page padding
32/28; right panel 24 px padding; 8 px spacing grid.

**Components in use:** chip tiles (format), segmented control (quality), pill badge ("PREMIUM"), InfoBars,
cards, icon buttons (32×32 transparent), primary accent button (44 px tall in the footer), dashed drop zone,
thumbnails (64×44, radius 5), progress bars.

**Motion:** page entrance transitions, list add/remove/reposition transitions, brush transitions on chips; nothing
decorative.

App icon: rounded square in graphite gradient with two arrows: copper (→) above, soft white (←) below
(`design/logo.svg`).

---

## 7. Content and tone

Plain, friendly, specific, honest; British spelling ("colour", "licence"); no jargon in the default view (codec
names only in summaries and Advanced). Explain consequences, not mechanics ("Transparent areas will be filled with
white"). Errors say what happened and what to do ("Another app is using this file… Close that app and try again.").

---

## 8. Data the UI shows (for realistic mock content)

- Media: name, size, duration, resolution, fps, codec, sample rate, channels, frames, transparency
- Per job: status, %, elapsed, time left (only after enough real data), speed (e.g. 2.1×), encoder (hardware or
  not), settings summary, output name/size, savings %, errors
- Sample content: "Holiday in Lisbon.mp4" (1920×1080, 0:20, 14.2 MB), "Interview take 3.mov" (1280×720, 0:12),
  "Morning Light.flac" (0:30, 48 kHz), "Studio portrait.jpg" (2400×1600), "Logo with transparency.png"

---

## 9. Ideas a redesign could explore (optional)

- A clearer "decision" pattern for blocking choices (transparency, animation) and for premium gates.
- A before/after size visual on finished jobs and in Compression Studio.
- A compact mode for the right panel at 900–1100 px widths.
- Friendlier format picking for non-experts (e.g. "For phones", "For the web", "Smallest") mapped to real formats.
- A richer empty state and first-run moment (privacy promise, drag-and-drop hint).
- Premium page that sells outcomes (speed, batches, presets) without dark patterns.

---

## 10. Don't change (functional rules the design must respect)

Single-select formats per media type · four quality levels · decisions block Convert until answered · estimates
shown as ranges and labelled · overwrite dialog with Keep both default · Premium pill and lock on every gated
control · free users' locked hardware switch shows Off · keyboard shortcuts above · works at 900 px wide · light,
dark and high-contrast themes.
