using System.Text.Json;
using System.Text.Json.Serialization;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Licensing;

/// <summary>Premium capabilities. Every gate in the UI and queue goes through <see cref="EntitlementService"/>.</summary>
public enum Feature
{
    BatchConversion,
    AdvancedVideo,
    AdvancedAudio,
    AdvancedImage,
    AdvancedCompression,
    CustomEncoding,
    AllFormats,
    QueueManagement,
    MetadataControls,
    ExportReports,
    /// <summary>GPU encoding (NVIDIA NVENC, Intel Quick Sync, AMD AMF): several times faster.</summary>
    HardwareAcceleration,
    /// <summary>Saving and re-applying named sets of output settings.</summary>
    SavedPresets,
}

/// <summary>
/// Free-tier limits, compiled into the app as an embedded resource. This is configuration, not proof of
/// purchase: premium status only ever comes from a verified <see cref="ILicenseProvider"/>.
/// </summary>
public sealed record EntitlementPolicy
{
    public string PremiumStoreId { get; init; } = "";
    public string PremiumDisplayName { get; init; } = "Convert Studio Premium";
    public FreeTier Free { get; init; } = new();

    public sealed record FreeTier
    {
        public int MaxFilesPerConversion { get; init; } = 1;
        public string[] VideoFormats { get; init; } = [];
        public string[] AudioFormats { get; init; } = [];
        public string[] ImageFormats { get; init; } = [];
        public string[] Presets { get; init; } = [];

        /// <summary>Whether free users get GPU-accelerated encoding. Free conversions otherwise use the processor.</summary>
        public bool HardwareAcceleration { get; init; }

        /// <summary>Whether free users can save and apply presets.</summary>
        public bool SavedPresets { get; init; }
    }

    public static EntitlementPolicy LoadEmbedded()
    {
        using var stream = typeof(EntitlementPolicy).Assembly.GetManifestResourceStream("ConvertStudio.Core.Licensing.entitlement-policy.json")
            ?? throw new InvalidOperationException("Entitlement policy resource missing.");
        return JsonSerializer.Deserialize<EntitlementPolicy>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Entitlement policy is invalid.");
    }
}

/// <summary>
/// Decides whether a Microsoft Store add-on licence is the Premium add-on. Pure logic so it can be tested
/// without the Store. Fails closed: an empty or placeholder Store ID never matches anything.
/// </summary>
public static class PremiumLicenseMatcher
{
    public const string OfferToken = "premium";

    /// <summary>True when the policy's Store ID is a real 12-character Store ID (not empty, not the placeholder).</summary>
    public static bool IsConfigured(string? storeId) =>
        storeId is { Length: 12 } && storeId.All(char.IsAsciiLetterOrDigit) && !storeId.Contains("PLACEHOLDER", StringComparison.OrdinalIgnoreCase);

    /// <param name="licenseKey">Key from StoreAppLicense.AddOnLicenses: the SKU Store ID, e.g. "9NBLGGH4R2R6/0010".</param>
    /// <param name="offerToken">The add-on's InAppOfferToken (its Product ID in Partner Center).</param>
    public static bool IsPremium(string? licenseKey, string? offerToken, bool isActive, string? storeId)
    {
        if (!isActive) return false;
        if (string.Equals(offerToken, OfferToken, StringComparison.OrdinalIgnoreCase)) return true;
        if (!IsConfigured(storeId) || string.IsNullOrEmpty(licenseKey)) return false;
        return string.Equals(licenseKey, storeId, StringComparison.OrdinalIgnoreCase)
               || licenseKey.StartsWith(storeId + "/", StringComparison.OrdinalIgnoreCase);
    }
}

public enum LicenseSource { None, MicrosoftStore, Development }

/// <summary>A verified licence state. Only <see cref="ILicenseProvider"/> implementations create these.</summary>
public sealed record LicenseState(bool IsPremium, LicenseSource Source, DateTimeOffset CheckedAt, string? Problem = null)
{
    public static LicenseState Free(string? problem = null) => new(false, LicenseSource.None, DateTimeOffset.Now, problem);
}

public enum PurchaseStatus
{
    Succeeded,
    AlreadyOwned,
    Cancelled,
    NetworkError,
    ServerError,
    NotAvailable,
    Failed,
}

public sealed record PurchaseOutcome(PurchaseStatus Status, string Message, string? TechnicalDetails = null);

public sealed record PremiumProduct(string StoreId, string Title, string FormattedPrice, string? Description);

/// <summary>Source of truth for whether Premium is owned. Production: Microsoft Store.</summary>
public interface ILicenseProvider
{
    LicenseSource Source { get; }

    /// <summary>Reads the current entitlement. Must not return premium unless the store confirms it.</summary>
    Task<LicenseState> GetLicenseAsync(CancellationToken ct = default);

    Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default);

    Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default);

    /// <summary>Raised when the store reports a licence change (e.g. purchase on another device, refund).</summary>
    event Action? LicenseChanged;
}

public sealed class EntitlementService
{
    private readonly ILicenseProvider _provider;
    private LicenseState _state = LicenseState.Free();

    public EntitlementService(ILicenseProvider provider, EntitlementPolicy policy)
    {
        _provider = provider;
        Policy = policy;
        _provider.LicenseChanged += () => _ = RefreshAsync();
    }

    public EntitlementPolicy Policy { get; }

    public LicenseState State => _state;

    public bool IsPremium => _state.IsPremium;

    public LicenseSource ProviderSource => _provider.Source;

    public event Action? Changed;

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private int _purchaseInProgress;

    /// <summary>Delays between licence checks after a successful purchase, while the Store licence propagates.</summary>
    public IReadOnlyList<TimeSpan> ConfirmationRetryDelays { get; init; } =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    public bool IsPurchaseInProgress => Volatile.Read(ref _purchaseInProgress) == 1;

    public async Task<LicenseState> RefreshAsync(CancellationToken ct = default)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        LicenseState next;
        bool changed;
        try
        {
            try
            {
                next = await _provider.GetLicenseAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Keep the last verified state on transient errors; Windows caches Store licences for offline use.
                next = _state with { Problem = "Couldn't check your licence right now." };
            }
            changed = next.IsPremium != _state.IsPremium;
            _state = next;
        }
        finally
        {
            _refreshGate.Release();
        }
        if (changed || next.Problem is not null) Changed?.Invoke();
        return next;
    }

    public Task<PremiumProduct?> GetProductAsync(CancellationToken ct = default) => _provider.GetPremiumProductAsync(ct);

    /// <summary>
    /// Starts a purchase. Premium unlocks only after the licence is re-read from the store and confirmed,
    /// never directly from the purchase result.
    ///
    /// Duplicate-purchase protection: only one purchase can be in progress at a time (further calls return
    /// immediately without contacting the Store), and no purchase is started when Premium is already owned.
    /// The Microsoft Store also refuses to sell a durable add-on twice to the same account.
    /// </summary>
    public async Task<PurchaseOutcome> PurchaseAsync(CancellationToken ct = default)
    {
        if (IsPremium)
            return new PurchaseOutcome(PurchaseStatus.AlreadyOwned, "You already own Premium. Nothing was charged.");
        if (Interlocked.CompareExchange(ref _purchaseInProgress, 1, 0) != 0)
            return new PurchaseOutcome(PurchaseStatus.Failed, "A purchase is already in progress. Finish it in the Microsoft Store window.");

        try
        {
            // Check ownership first, in case Premium was bought on another device and isn't cached yet.
            if ((await RefreshAsync(ct).ConfigureAwait(false)).IsPremium)
                return new PurchaseOutcome(PurchaseStatus.AlreadyOwned, "You already own Premium. It has been restored. Nothing was charged.");

            var outcome = await _provider.PurchasePremiumAsync(ct).ConfigureAwait(false);
            if (outcome.Status is not (PurchaseStatus.Succeeded or PurchaseStatus.AlreadyOwned)) return outcome;

            // The licence can take a moment to appear after a purchase; re-check a few times before giving up.
            var state = await RefreshAsync(ct).ConfigureAwait(false);
            foreach (var delay in ConfirmationRetryDelays)
            {
                if (state.IsPremium) break;
                await Task.Delay(delay, ct).ConfigureAwait(false);
                state = await RefreshAsync(ct).ConfigureAwait(false);
            }
            if (!state.IsPremium)
                return new PurchaseOutcome(PurchaseStatus.Failed,
                    "The Store reported a purchase, but the licence couldn't be confirmed yet. Don't buy again: use “Restore purchase” in a minute.",
                    outcome.TechnicalDetails);
            return outcome;
        }
        finally
        {
            Volatile.Write(ref _purchaseInProgress, 0);
        }
    }

    public bool IsAllowed(Feature feature) => IsPremium || feature switch
    {
        Feature.HardwareAcceleration => Policy.Free.HardwareAcceleration,
        Feature.SavedPresets => Policy.Free.SavedPresets,
        _ => false,
    };

    public bool IsFormatAllowed(OutputFormat format)
    {
        if (IsPremium) return true;
        var list = format.Kind switch
        {
            MediaKind.Video => Policy.Free.VideoFormats,
            MediaKind.Audio => Policy.Free.AudioFormats,
            MediaKind.Image => Policy.Free.ImageFormats,
            _ => [],
        };
        return list.Contains(format.Id, StringComparer.Ordinal);
    }

    public bool IsPresetAllowed(QualityPreset preset) =>
        IsPremium || Policy.Free.Presets.Contains(preset.ToString(), StringComparer.Ordinal);

    public int MaxFilesPerConversion => IsPremium ? int.MaxValue : Math.Max(1, Policy.Free.MaxFilesPerConversion);

    /// <summary>Final gate before a job is queued. Returns a user-facing reason when not allowed.</summary>
    public string? CheckRequest(ConversionRequest request)
    {
        if (IsPremium) return null;
        if (!IsFormatAllowed(request.Format)) return $"{request.Format.DisplayName} output is part of Premium.";
        if (!IsPresetAllowed(request.Preset)) return "Custom settings are part of Premium.";
        if (request.Video.TargetSizeBytes is not null) return "Target-size compression is part of Premium.";
        if (request.Video.Codec != VideoCodecChoice.Auto || request.Video.AudioCodec != AudioCodecChoice.Auto
            || request.Video.MaxFrameRate is not null || request.Video.MaxHeight is not null || request.Video.VideoBitrateKbps is not null
            || request.Video.AudioBitrateKbps is not null || request.Video.Subtitles != SubtitleMode.Keep
            || request.Video.AudioTracks is AudioTrackMode.All or AudioTrackMode.Specific)
            return "Advanced video settings are part of Premium.";
        if (!request.Video.PreserveMetadata || !request.Audio.PreserveMetadata) return "Metadata controls are part of Premium.";
        if (request.Audio.SampleRate is not null || request.Audio.Channels is not null || request.Audio.BitDepth is not null)
            return "Advanced audio settings are part of Premium.";
        if (request.Image.Lossless || request.Image.Quality is not null || request.Image.MaxWidth is not null || request.Image.MaxHeight is not null)
            return "Advanced image settings are part of Premium.";
        if (request.Audio.BitrateKbps is not null) return "Advanced audio settings are part of Premium.";
        return null;
    }
}

/// <summary>Used when no store is available (e.g. unpackaged builds): always free, with an explanation.</summary>
public sealed class UnavailableLicenseProvider(string reason) : ILicenseProvider
{
    public LicenseSource Source => LicenseSource.None;
    public event Action? LicenseChanged { add { } remove { } }
    public Task<LicenseState> GetLicenseAsync(CancellationToken ct = default) => Task.FromResult(LicenseState.Free(reason));
    public Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default) => Task.FromResult<PremiumProduct?>(null);
    public Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default) =>
        Task.FromResult(new PurchaseOutcome(PurchaseStatus.NotAvailable, reason));
}

#if DEV_LICENSING
/// <summary>
/// DEBUG BUILDS ONLY. Simulates Store purchase outcomes so the purchase UI can be tested without charging money.
/// This type does not exist in Release builds (the DEV_LICENSING symbol is never defined there, and the
/// build fails if it is). State is held in memory only and resets when the app restarts.
/// </summary>
public sealed class DevelopmentLicenseProvider : ILicenseProvider
{
    private bool _owned;

    public LicenseSource Source => LicenseSource.Development;

    public event Action? LicenseChanged;

    /// <summary>What the next simulated purchase returns.</summary>
    public PurchaseStatus NextPurchaseResult { get; set; } = PurchaseStatus.Succeeded;

    public bool SimulateOffline { get; set; }

    public async Task<LicenseState> GetLicenseAsync(CancellationToken ct = default)
    {
        await Task.Delay(150, ct).ConfigureAwait(false);
        return new LicenseState(_owned, LicenseSource.Development, DateTimeOffset.Now,
            SimulateOffline ? "Offline (simulated) – using the last known licence." : null);
    }

    public Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default) =>
        Task.FromResult<PremiumProduct?>(new PremiumProduct("DEV-PREMIUM", "Convert Studio Premium (test)", "Test price", "Simulated product for development."));

    /// <summary>How many purchase requests reached the simulated Store (used to verify no duplicates).</summary>
    public int PurchaseCalls => _purchaseCalls;
    private int _purchaseCalls;

    public async Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default)
    {
        var n = Interlocked.Increment(ref _purchaseCalls);
        Logging.AppLog.Info($"Simulated Store purchase request #{n} (outcome: {NextPurchaseResult})");
        await Task.Delay(600, ct).ConfigureAwait(false);
        if (SimulateOffline) return new(PurchaseStatus.NetworkError, "You appear to be offline. Connect to the internet and try again.");
        switch (NextPurchaseResult)
        {
            case PurchaseStatus.Succeeded when _owned:
                return new(PurchaseStatus.AlreadyOwned, "You already own Premium.");
            case PurchaseStatus.Succeeded:
                _owned = true;
                LicenseChanged?.Invoke();
                return new(PurchaseStatus.Succeeded, "Thank you! Premium is now unlocked.");
            default:
                return StoreMessages.For(NextPurchaseResult);
        }
    }

    public void ResetOwnership()
    {
        _owned = false;
        LicenseChanged?.Invoke();
    }
}
#endif

public static class StoreMessages
{
    public static PurchaseOutcome For(PurchaseStatus status, string? details = null) => status switch
    {
        PurchaseStatus.Succeeded => new(status, "Thank you! Premium is now unlocked.", details),
        PurchaseStatus.AlreadyOwned => new(status, "You already own Premium. It has been restored.", details),
        PurchaseStatus.Cancelled => new(status, "The purchase was cancelled. You haven't been charged.", details),
        PurchaseStatus.NetworkError => new(status, "The Microsoft Store couldn't be reached. Check your connection and try again.", details),
        PurchaseStatus.ServerError => new(status, "The Microsoft Store had a problem completing the purchase. Please try again later.", details),
        PurchaseStatus.NotAvailable => new(status, "Purchasing isn't available in this version of the app.", details),
        _ => new(status, "The purchase couldn't be completed.", details),
    };
}
