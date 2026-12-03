# Microsoft Store release guide

This is the end-to-end process for publishing Convert Studio. **Status at the time of writing:** the MSIX package builds (`tools/package.ps1` produces `artifacts/msix/ConvertStudio.App_1.0.0.0_x64.msix`, 103 MB). It has **not** yet been associated with a Partner Center app, signed, installed as a package, purchase-tested against the live Store, or submitted for certification. Each of those steps is described below and must be done by the publisher account owner.

## 1. Packaging

- Single-project MSIX (`EnableMsixTooling`). Dev builds are unpackaged (`WindowsPackageType=None`) and self-contained. Store builds pass `-p:WindowsPackageType=MSIX`.
- Build: `powershell -File tools\package.ps1` (x64). For ARM64, add an ARM64 LGPL FFmpeg build and run `-Platforms x64,ARM64`; the Store accepts multiple packages per submission.
- The Windows App SDK runtime is a framework dependency in Store builds and is installed automatically by the Store.
- Capabilities: **only `runFullTrust`**, which every WinUI 3 desktop app requires. There is no `broadFileSystemAccess`: users grant access per file via pickers, drag-and-drop or "Open with". There is no `internetClient`: Store licensing works without it for full-trust apps.
- Version: `Package.appxmanifest` `Identity/@Version` and `<Version>` in the csproj. The Store requires the revision component (4th number) to be 0.

## 2. Application identity

1. Partner Center › Apps and games › **New product** › MSIX or PWA app › reserve the name "Convert Studio".
2. Product management › **Product identity**: copy `Package/Identity/Name`, `Package/Identity/Publisher` and `PublisherDisplayName`.
3. Replace the placeholders in `src/ConvertStudio.App/Package.appxmanifest` (`ConvertStudio.Development`, `CN=Convert Studio Development`).
4. If you use Visual Studio, *Project › Publish › Associate App with the Store* does steps 2–3 automatically.

## 3. FFmpeg distribution and licensing

- Use only the **LGPL shared** build. `tools/update-ffmpeg.ps1` refuses anything else and verifies the published SHA-256.
- Ship `ffmpeg/LICENSE.txt`, `Legal/THIRD_PARTY_LICENSES.md` and `Legal/PRIVACY.md` (included automatically by the csproj).
- **Before submitting:** collect the licence texts of every library in the FFmpeg build into `Legal/`, and have counsel review the two open items in THIRD_PARTY_LICENSES.md (LGPL-3 replaceability under MSIX, and codec patents for your sales markets).
- Store policy 10.2.x: bundled executables are allowed when they are part of the package and declared. FFmpeg runs from the package folder as a child process, which is permitted for full-trust apps. The executable is not downloaded at runtime.
- Release notes / store listing: mention "Uses FFmpeg under the LGPLv3" and link to the source.

## 4. Store association and identity check

After step 2, build the MSIX and confirm `Windows.ApplicationModel.Package.Current` resolves in the packaged app: Settings › About should show the version **without** "(development build)".

## 5. Purchase configuration (one-time Premium)

1. Partner Center › your app › **Add-ons** › Create new add-on › type **Durable** (a non-consumable).
   - **Product ID:** `premium`. The app also matches the add-on by Store ID; see below.
   - **Product lifetime:** Forever.
2. Set the **price** in *Pricing and availability* (e.g. a Tier). The app reads the localised price from the Store (`GetStoreProductsAsync`), so changing the price needs no code change.
3. Store listing for the add-on: title "Convert Studio Premium" and a short description.
4. Copy the add-on's **Store ID** (12 characters, e.g. `9NXXXXXXXXXX`) into `src/ConvertStudio.Core/Licensing/entitlement-policy.json` → `premiumStoreId`.
5. The app itself stays free, with no free trial needed: the free tier *is* the trial. Free-tier limits are in the same JSON file (`free` section).

How the code uses it (`StoreLicenseProvider`):
- Ownership: `StoreContext.GetAppLicenseAsync()` → `AddOnLicenses` entry with `IsActive` whose key starts with the Store ID, or whose `InAppOfferToken` is `premium`.
- Purchase: `RequestPurchaseAsync(storeId)`. `Succeeded`/`AlreadyPurchased` trigger a **licence re-read**, and Premium unlocks only if that confirms it. `NotPurchased` is reported as cancelled; `NetworkError`/`ServerError` get specific messages.
- Restore: "Restore purchase" re-reads the licence. Purchases follow the Microsoft account across devices.
- Offline: Windows caches Store licences, so `GetAppLicenseAsync` works offline. `OfflineLicensesChanged` triggers a refresh.
- `InitializeWithWindow` is called with the main window handle, as desktop apps require.

## 6. Testing

### Automated (no Store needed)
```
tests\ConvertStudio.Core.Tests\bin\x64\Debug\net10.0-windows10.0.19041.0\ConvertStudio.Core.Tests.exe
```
118 tests: real conversions, reliability, security, entitlement logic (including cancelled, failed and unconfirmed purchases).

### Purchase UI without real money
Debug builds use `DevelopmentLicenseProvider`. Settings › Developer lets you choose the next outcome (success, cancel, network error, server error), simulate offline, and reset. `tools/verify-release.ps1` proves none of this exists in Release.

### Real Store purchase testing (must be done by the publisher)
1. Complete steps 2 and 5, then submit the app (it can be *hidden*: Visibility › "Hide this product in the Store" with a private audience or a package flight).
2. Once it's published to the private audience, install it from the Store with a **test account in the private audience**.
3. Buy Premium. Partner Center lets you configure **test payment** for accounts in your organisation, or buy and then refund.
4. Verify: purchase succeeds and Premium unlocks; cancelling the dialog shows "cancelled" and stays free; airplane mode shows the network error and keeps the cached licence; reinstalling, or using another PC with the same account, restores Premium via "Restore purchase".
5. Sideloaded MSIX builds can call the Store APIs only after association **and** with a package identity matching the Store reservation. Unassociated sideloads report "no licence".

### Local sideload of the MSIX
The Store signs packages, so local packages are unsigned. To install one locally:
```powershell
# One-time: create a test certificate whose subject matches Identity/@Publisher, then trust it (admin)
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=Convert Studio Development" -CertStoreLocation Cert:\CurrentUser\My
# Sign (signtool comes with the Windows SDK)
signtool sign /fd SHA256 /sha1 $cert.Thumbprint artifacts\msix\ConvertStudio.App_1.0.0.0_x64.msix
Add-AppxPackage artifacts\msix\ConvertStudio.App_1.0.0.0_x64.msix
```
Trusting a test certificate changes machine security settings. Do it on a test machine, and remove the certificate afterwards. **This has not been performed in development.**

### Store-readiness tools (added)

| Step | Command | Needs |
|---|---|---|
| Build a local test package | `powershell -File tools\package.ps1 -LocalTest` | Nothing |
| Install, test and uninstall the packaged app | `powershell -File tools\test-packaged.ps1` | Developer Mode on |
| Run the Store's automated certification checks | `powershell -File tools\run-wack.ps1` | Administrator PowerShell |
| Build the real submission | `powershell -File tools\package.ps1` | Real identity and Premium Store ID filled in (it refuses otherwise) |

`run-wack.ps1` trusts a temporary self-signed certificate only while the kit runs, and always removes it afterwards.

## 7. Certification checklist

- [ ] Windows App Certification Kit (WACK) passes on the packaged build.
- [ ] Privacy policy URL: host PRIVACY.md publicly and enter the URL in Partner Center (required because the app accesses user files).
- [ ] Age rating questionnaire (IARC): no user-generated content sharing, no ads, no purchases beyond the add-on.
- [ ] Store listing: screenshots (from `tools/capture-window.ps1`), description, features, "Uses FFmpeg (LGPL)".
- [ ] Declare `runFullTrust` justification: "Desktop app that runs the bundled FFmpeg media engine locally."
- [ ] Test on Windows 10 22H2 (minimum 19041) and Windows 11, and on a PC without a GPU (software fallback).
- [ ] Test on a Windows **N** edition: H.264 then needs the Media Feature Pack, and the app explains this.
- [ ] Accessibility: Narrator pass on all pages; keyboard-only pass.
- [ ] Legal review items in THIRD_PARTY_LICENSES.md resolved.

Certification has **not** been attempted. Don't claim the app is certified until Partner Center reports it.

## 8. Publishing

1. Partner Center › Submissions › upload `.msix` (or `.msixupload`) for each architecture.
2. Pricing: app **Free**; Premium add-on priced as chosen. There are no subscriptions.
3. Properties: category *Multimedia design* or *Photo & video*; declare "Accesses files you choose".
4. Submit → certification (typically 1–3 business days) → publish.
5. Updates: increase the version, rebuild with `tools/package.ps1`, and submit a new package. The Store delivers updates automatically.
