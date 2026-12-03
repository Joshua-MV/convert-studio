# Convert Studio

A native Windows app for converting and compressing video, audio and images, privately on your PC.

- **Native:** C# / .NET 10 / WinUI 3 (Windows App SDK), MSIX for the Microsoft Store. Not a web app, not Electron.
- **Local:** an LGPL FFmpeg build runs on your PC. No uploads, accounts, ads or telemetry.
- **Honest:** real progress from FFmpeg, estimates labelled as estimates, no silent overwrites, quality loss, transparency loss or dropped animation.
- **Freemium:** a useful free tier, and Premium as a one-time Microsoft Store purchase.

## Repository layout

```
src/ConvertStudio.Core/     engine, planner, queue, storage, licensing (no UI)
src/ConvertStudio.App/      WinUI 3 app, design system, MSIX manifest and assets
tests/ConvertStudio.Core.Tests/   118 unit + real-conversion tests
tools/                      FFmpeg updater, packaging, release verification, UI test helpers
design/logo.svg             brand mark (all icons are rendered from it)
docs/STATUS.md              phase report, test results, known issues, remaining work
```

## Build and run

Requirements: Windows 10 19041+ or 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download). Visual Studio is optional.

```powershell
# 1. Media engine (LGPL FFmpeg; downloads ~80 MB and verifies its checksum)
powershell -File tools\update-ffmpeg.ps1

# 2. Run the app (Debug: unpackaged, simulated Store purchases)
dotnet build src\ConvertStudio.App\ConvertStudio.App.csproj -p:Platform=x64 -r win-x64
src\ConvertStudio.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\ConvertStudio.exe

# 3. Tests
dotnet build tests\ConvertStudio.Core.Tests
tests\ConvertStudio.Core.Tests\bin\x64\Debug\net10.0-windows10.0.19041.0\ConvertStudio.Core.Tests.exe

# 4. Store package (verifies the Release build first)
powershell -File tools\package.ps1
```

## Documentation

- [ARCHITECTURE.md](ARCHITECTURE.md): structure and design decisions
- [SECURITY.md](SECURITY.md): threat model and protections
- [PRIVACY.md](PRIVACY.md): what is processed, stored and transmitted
- [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md): FFmpeg/LGPL, codec patents, packages
- [MICROSOFT_STORE_RELEASE.md](MICROSOFT_STORE_RELEASE.md): identity, add-on, testing, certification, publishing
- [docs/STATUS.md](docs/STATUS.md): what's done, what's tested, what's left
