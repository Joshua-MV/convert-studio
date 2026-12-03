using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Logging;
using Windows.Services.Store;

namespace ConvertStudio.Services;

/// <summary>
/// Microsoft Store licensing for the one-time "Premium" durable add-on.
///
/// <list type="bullet">
/// <item>Ownership is read from <see cref="StoreContext.GetAppLicenseAsync"/>; Windows caches Store licences,
///   so a confirmed purchase keeps working offline.</item>
/// <item>A purchase result is never trusted on its own: <see cref="EntitlementService"/> re-reads the licence
///   after <see cref="RequestPurchaseAsync"/> and only unlocks if the add-on licence is active.</item>
/// <item>Nothing about the licence is written to disk by the app.</item>
/// </list>
/// Requires package identity (MSIX) and a Store association. See MICROSOFT_STORE_RELEASE.md.
/// </summary>
public sealed class StoreLicenseProvider : ILicenseProvider
{
    private readonly string _storeId;
    private readonly Func<nint> _windowHandle;
    private StoreContext? _context;

    public StoreLicenseProvider(string premiumStoreId, Func<nint> windowHandle)
    {
        _storeId = premiumStoreId;
        _windowHandle = windowHandle;
    }

    public LicenseSource Source => LicenseSource.MicrosoftStore;

    public event Action? LicenseChanged;

    private StoreContext Context
    {
        get
        {
            if (_context is not null) return _context;
            _context = StoreContext.GetDefault();
            // Desktop apps must associate Store UI with their window.
            WinRT.Interop.InitializeWithWindow.Initialize(_context, _windowHandle());
            _context.OfflineLicensesChanged += (_, _) => LicenseChanged?.Invoke();
            return _context;
        }
    }

    public async Task<LicenseState> GetLicenseAsync(CancellationToken ct = default)
    {
        var license = await Context.GetAppLicenseAsync().AsTask(ct);
        if (license is null)
            return LicenseState.Free("The Microsoft Store licence couldn't be read.");

        // AddOnLicenses is keyed by SKU Store ID ("9XXXXXXXXXXX/0010"). Matching fails closed (see PremiumLicenseMatcher).
        var owned = license.AddOnLicenses.Any(kv =>
            PremiumLicenseMatcher.IsPremium(kv.Key, kv.Value.InAppOfferToken, kv.Value.IsActive, _storeId));
        return new LicenseState(owned, LicenseSource.MicrosoftStore, DateTimeOffset.Now);
    }

    public async Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await Context.GetStoreProductsAsync(["Durable"], [_storeId]).AsTask(ct);
            if (result.ExtendedError is not null)
            {
                AppLog.Warn($"Store product query failed: 0x{result.ExtendedError.HResult:X8}");
                return null;
            }
            if (!result.Products.TryGetValue(_storeId, out var product)) return null;
            return new PremiumProduct(product.StoreId, product.Title, product.Price.FormattedPrice, product.Description);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AppLog.Warn($"Store product query threw {e.GetType().Name}");
            return null;
        }
    }

    public async Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default)
    {
        StorePurchaseResult result;
        try
        {
            result = await Context.RequestPurchaseAsync(_storeId).AsTask(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AppLog.Warn($"Store purchase threw {e.GetType().Name}");
            return StoreMessages.For(PurchaseStatus.Failed, e.Message);
        }

        var details = result.ExtendedError is null ? null : $"0x{result.ExtendedError.HResult:X8} {result.ExtendedError.Message}";
        var status = result.Status switch
        {
            StorePurchaseStatus.Succeeded => PurchaseStatus.Succeeded,
            StorePurchaseStatus.AlreadyPurchased => PurchaseStatus.AlreadyOwned,
            StorePurchaseStatus.NotPurchased => PurchaseStatus.Cancelled,
            StorePurchaseStatus.NetworkError => PurchaseStatus.NetworkError,
            StorePurchaseStatus.ServerError => PurchaseStatus.ServerError,
            _ => PurchaseStatus.Failed,
        };
        AppLog.Info($"Store purchase finished: {status}");
        return StoreMessages.For(status, details);
    }
}

public static class LicenseProviderFactory
{
    public static ILicenseProvider Create(IServiceProvider services)
    {
        var policy = (EntitlementPolicy)services.GetService(typeof(EntitlementPolicy))!;
#if DEV_LICENSING
        // Debug builds: simulated purchases so the flow can be tested without charging money.
        // Set CONVERTSTUDIO_USE_STORE=1 to exercise the real Store API in a packaged Debug build.
        if (Environment.GetEnvironmentVariable("CONVERTSTUDIO_USE_STORE") != "1")
            return new DevelopmentLicenseProvider();
#endif
        if (!PackageInfo.HasIdentity)
            return new UnavailableLicenseProvider("Purchases need the Microsoft Store version of Convert Studio.");
        return new StoreLicenseProvider(policy.PremiumStoreId, () => WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
    }
}

public static class PackageInfo
{
    public static bool HasIdentity { get; } = Detect();

    private static bool Detect()
    {
        try { return Windows.ApplicationModel.Package.Current is not null; }
        catch (InvalidOperationException) { return false; }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    public static string Version
    {
        get
        {
            if (HasIdentity)
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}";
            }
            return typeof(PackageInfo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }
}
