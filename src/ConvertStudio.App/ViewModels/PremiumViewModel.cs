using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConvertStudio.Core.Licensing;
using Microsoft.UI.Xaml.Controls;

namespace ConvertStudio.ViewModels;

public sealed record FeatureRow(string Title, string Free, string Premium);

public sealed partial class PremiumViewModel : ObservableObject
{
    private readonly EntitlementService _entitlements;

    public PremiumViewModel(EntitlementService entitlements)
    {
        _entitlements = entitlements;
        _entitlements.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(Refresh);
        Refresh();
    }

    public IReadOnlyList<FeatureRow> Features { get; } =
    [
        new("Convert video, audio and images", "✓", "✓"),
        new("Quality presets", "✓", "✓"),
        new("Conversion history", "✓", "✓"),
        new("Files per conversion", "One at a time", "Unlimited batches"),
        new("Video encoding on your graphics card", "Processor only", "Lighter on your PC; AV1 much faster"),
        new("Saved presets for your favourite settings", "—", "✓"),
        new("Output formats", "Most popular", "All formats"),
        new("Resolution, frame rate and codec control", "—", "✓"),
        new("Target-size compression", "—", "✓"),
        new("Custom bitrate, sample rate and quality", "—", "✓"),
        new("Multiple audio tracks and subtitles", "—", "✓"),
        new("Metadata controls", "—", "✓"),
        new("Image resizing and lossless WebP", "—", "✓"),
        new("Exportable conversion reports", "—", "✓"),
    ];

    [ObservableProperty] public partial bool IsPremium { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string PriceText { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial InfoBarSeverity MessageSeverity { get; set; }
    [ObservableProperty] public partial bool CanPurchase { get; set; } = true;

    public bool IsNotPremium => !IsPremium;
    partial void OnIsPremiumChanged(bool value) => OnPropertyChanged(nameof(IsNotPremium));

    private void Refresh()
    {
        IsPremium = _entitlements.IsPremium;
        if (_entitlements.State.Problem is { } p && !IsPremium)
        {
            Message = p;
            MessageSeverity = InfoBarSeverity.Informational;
        }
    }

    public async Task LoadAsync()
    {
        var product = await _entitlements.GetProductAsync();
        PriceText = product is null ? "One-time purchase" : $"{product.FormattedPrice}, one-time purchase";
        CanPurchase = _entitlements.ProviderSource != LicenseSource.None;
    }

    /// <summary>How long to wait on the Microsoft Store before giving the page back to the user.</summary>
    public static TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(45);

    [RelayCommand]
    private async Task PurchaseAsync()
    {
        IsBusy = true;
        Message = null;
        var purchase = _entitlements.PurchaseAsync();
        var first = await Task.WhenAny(purchase, Task.Delay(StallTimeout));
        if (first != purchase)
        {
            // The Store hasn't answered. Don't trap the user behind a spinner. The purchase keeps running:
            // EntitlementService refuses a second purchase meanwhile, and Premium unlocks when the Store confirms.
            IsBusy = false;
            Message = "Still waiting for the Microsoft Store. If its window didn't open, check the taskbar or try again later. You can't be charged twice: Premium unlocks automatically once the Store confirms the purchase.";
            MessageSeverity = InfoBarSeverity.Informational;
            _ = FinishLaterAsync(purchase);
            return;
        }
        ShowOutcome(purchase);
        IsBusy = false;
        Refresh();
    }

    private async Task FinishLaterAsync(Task<PurchaseOutcome> purchase)
    {
        try { await purchase; } catch { }
        ShowOutcome(purchase);
        Refresh();
    }

    private void ShowOutcome(Task<PurchaseOutcome> purchase)
    {
        if (purchase.IsFaulted || purchase.IsCanceled)
        {
            Message = "The purchase couldn't be completed. If the Store did take payment, Premium unlocks automatically once it confirms; you can also use Restore purchase. Don't buy again.";
            MessageSeverity = InfoBarSeverity.Error;
            return;
        }
        var outcome = purchase.Result;
        Message = outcome.Message;
        MessageSeverity = outcome.Status switch
        {
            PurchaseStatus.Succeeded or PurchaseStatus.AlreadyOwned => InfoBarSeverity.Success,
            PurchaseStatus.Cancelled => InfoBarSeverity.Informational,
            _ => InfoBarSeverity.Error,
        };
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        IsBusy = true;
        try
        {
            var state = await _entitlements.RefreshAsync();
            Message = state.IsPremium ? "Premium is active on this device." : state.Problem ?? "No Premium purchase was found for this Microsoft account.";
            MessageSeverity = state.IsPremium ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }
}
