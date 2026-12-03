# Third-party software

Convert Studio is proprietary software that includes the open-source components below. Their licences are reproduced or linked here as those licences require. This file ships inside the app (Settings › About › Licences).

## FFmpeg (media engine)

- **Version:** FFmpeg n8.1.3 (`n8.1.3-39-g660b5aa7db-20261123`)
- **Build:** `ffmpeg-n8.1-latest-win64-lgpl-shared-8.1.zip` from the FFmpeg-Builds project (https://github.com/FFmpeg-Builds/FFmpeg-Builds, formerly BtbN/FFmpeg-Builds). SHA-256 and download URL are recorded in `tools/ffmpeg/SOURCE.txt`.
- **Licence:** GNU Lesser General Public License **version 3 or later** (LGPL-3.0-or-later). The build is configured with `--enable-version3` and **without** `--enable-gpl` or `--enable-nonfree`. It contains no GPL components (no x264, x265, Xvid, or the like). The full licence text is in `ffmpeg/LICENSE.txt` inside the app.
- **How it is used:** FFmpeg is shipped unmodified as separate dynamic libraries (`avcodec-62.dll`, `avformat-62.dll`, `avfilter-11.dll`, `avutil-60.dll`, `swresample-6.dll`, `swscale-9.dll`, `avdevice-62.dll`) and the `ffmpeg.exe`/`ffprobe.exe` command-line tools. Convert Studio runs these as separate processes and does not link to them.
- **Source code:** the corresponding source is the FFmpeg `release/8.1` branch at the commit in the version string above (https://git.ffmpeg.org/ffmpeg.git), with the build scripts at https://github.com/FFmpeg-Builds/FFmpeg-Builds. **Written offer:** for three years from distribution of each version, we will provide the complete corresponding source of the FFmpeg build shipped in that version, on request, for no more than the cost of distribution, via the support contact on the Store listing.

### Libraries included in the FFmpeg build

The LGPL build links these external libraries (from its `configure` line). All are under licences compatible with LGPL-3.0 distribution:

| Library | Licence |
|---|---|
| LAME (MP3) | LGPL-2.0+ |
| libopus, libvorbis, libogg, libtheora | BSD-3-Clause |
| libvpx (VP8/VP9) | BSD-3-Clause + patent grant |
| libaom, dav1d, rav1e, SVT-AV1 (AV1) | BSD-2/3-Clause (+ AOMedia patent licence) |
| libwebp, libjxl, OpenJPEG | BSD |
| OpenH264 | BSD-2-Clause (see patent note) |
| Kvazaar | BSD-3-Clause |
| vvenc, uavs3d, liblcevc-dec | BSD-3-Clause |
| opencore-amr | Apache-2.0 (the reason for LGPL **v3**) |
| twolame, libbluray, libssh, GMP, FriBidi, librsvg, libplacebo | LGPL |
| SRT, ZeroMQ | MPL-2.0 |
| libass | ISC |
| FreeType | FreeType Licence (FTL) |
| HarfBuzz, libxml2, oneVPL, AMF headers, nv-codec-headers, fontconfig | MIT |
| zimg | WTFPL |
| zlib, liblzma, snappy, soxr, openmpt, game-music-emu, chromaprint, libvmaf, shaderc, Vulkan headers, OpenAL Soft, ARIB, RIST, LV2, VapourSynth headers | permissive (zlib/BSD/MIT/Apache/LGPL as applicable) |

Each project's licence text is available from its upstream repository. Before release, generate the full set of licence files from the FFmpeg-Builds tree for this exact build and add them to `Legal/` (tracked in MICROSOFT_STORE_RELEASE.md).

### LGPL obligations and how Convert Studio meets them

1. **Notice and licence text:** this file plus `ffmpeg/LICENSE.txt` in the package.
2. **Source availability:** links and written offer above.
3. **Use as a separate, replaceable library:** FFmpeg is dynamically linked and run as a separate process; it is not statically linked or modified.
4. **Allowing modification and replacement (LGPL-3 §4(d)):** see the open item below.

> **Open legal item (requires review before publishing).** MSIX packages install into a protected, signed folder, so end users cannot directly swap the FFmpeg DLLs in a Store install. Many commercial Store apps ship LGPL FFmpeg this way, and LGPL-3's "Installation Information" clause applies only to *User Products* (consumer hardware), not to software sold for general-purpose PCs. However, the replacement requirement in §4(d) should be reviewed by a lawyer. Options: (a) also offer an unpackaged build in which the DLLs can be replaced; (b) add an advanced setting to load a user-supplied FFmpeg folder, with integrity checking disabled and a warning. Neither is implemented yet.

### Codec patents (not a copyright licence issue, but commercial)

Software licences do not grant patent rights. Convert Studio is designed to avoid shipping unlicensed patented encoders:

- **H.264 and HEVC encoding** uses only Windows Media Foundation (`h264_mf`, `hevc_mf`; licensed by Microsoft as part of Windows) or the GPU vendor's hardware encoder (NVIDIA NVENC, Intel Quick Sync, AMD AMF). The bundled OpenH264 and Kvazaar encoders are **never selected**: Cisco's OpenH264 patent grant only covers binaries distributed by Cisco.
- **AAC encoding** uses FFmpeg's native encoder. Most core AAC-LC patents have expired; confirm with counsel. Alternatively, switching to `aac_mf` (Windows' licensed encoder) is a one-line change in `ConversionPlanner`.
- **MP3** patents expired in 2017. **VP8, VP9, AV1, Opus, Vorbis and FLAC** are royalty-free.
- **Decoding** of patented formats (H.264, HEVC, AAC and others) uses FFmpeg's decoders. Have counsel confirm the patent position for your markets.

## .NET and Windows components (NuGet)

| Package | Version | Licence |
|---|---|---|
| Microsoft.WindowsAppSDK | 2.6.5 | MIT, with Microsoft software licence terms for redistributable runtime components |
| CommunityToolkit.Mvvm | 8.4.2 | MIT |
| Microsoft.Extensions.DependencyInjection | 10.0.15 | MIT |
| Microsoft.Data.Sqlite | 10.0.15 | MIT |
| SQLitePCLRaw (bundle_e_sqlite3) | transitive | Apache-2.0 |
| SQLite | transitive | Public domain |
| .NET 10 runtime | 10.0 | MIT |

Test-only (not shipped): xunit.v3 (Apache-2.0), Microsoft.NET.Test.Sdk (MIT).

## Fonts and icons

Convert Studio uses the Segoe UI Variable and Segoe Fluent Icons fonts that ship with Windows. They are not redistributed. The Convert Studio logo is original artwork (`design/logo.svg`).
