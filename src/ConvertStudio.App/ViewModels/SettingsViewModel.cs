using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Media;
using ConvertStudio.Core.Settings;
using ConvertStudio.Services;

namespace ConvertStudio.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly IMediaEngine _engine;
    private readonly TempFileManager _temp;
    private readonly HistoryStore _history;
    private readonly PickerService _pickers;
    private readonly DialogService _dialogs;
    private readonly ShellService _shell;
    private readonly EntitlementService _entitlements;
    private readonly NavigationService _navigation;
    private bool _loading;

    public SettingsViewModel(SettingsStore store, IMediaEngine engine, TempFileManager temp, HistoryStore history, PickerService pickers,
        DialogService dialogs, ShellService shell, EntitlementService entitlements, NavigationService navigation)
    {
        _store = store;
        _engine = engine;
        _temp = temp;
        _history = history;
        _pickers = pickers;
        _dialogs = dialogs;
        _shell = shell;
        _entitlements = entitlements;
        _navigation = navigation;
        _entitlements.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(RefreshLicence);

        ThemeOptions = [new("Use Windows setting", ThemePreference.System), new("Light", ThemePreference.Light), new("Dark", ThemePreference.Dark)];
        PresetOptions = [new("Original", QualityPreset.Original), new("Best", QualityPreset.High), new("Balanced", QualityPreset.Balanced), new("Smaller", QualityPreset.Small)];
        VideoFormatOptions = FormatCatalog.Video.Select(f => new Option<string>(f.DisplayName, f.Id)).ToList();
        AudioFormatOptions = FormatCatalog.Audio.Select(f => new Option<string>(f.DisplayName, f.Id)).ToList();
        ImageFormatOptions = FormatCatalog.Image.Select(f => new Option<string>(f.DisplayName, f.Id)).ToList();
        ConcurrencyOptions = [new($"Automatic ({AppSettings.AutomaticConcurrency})", 0), .. Enumerable.Range(1, AppSettings.MaxAllowedConcurrency).Select(n => new Option<int>(n == 1 ? "1 at a time" : $"{n} at a time", n))];
        Load();
    }

    public IReadOnlyList<Option<ThemePreference>> ThemeOptions { get; }
    public IReadOnlyList<Option<QualityPreset>> PresetOptions { get; }
    public IReadOnlyList<Option<string>> VideoFormatOptions { get; }
    public IReadOnlyList<Option<string>> AudioFormatOptions { get; }
    public IReadOnlyList<Option<string>> ImageFormatOptions { get; }
    public IReadOnlyList<Option<int>> ConcurrencyOptions { get; }

    [ObservableProperty] public partial Option<ThemePreference>? Theme { get; set; }
    [ObservableProperty] public partial string? OutputFolder { get; set; }
    [ObservableProperty] public partial Option<string>? VideoFormat { get; set; }
    [ObservableProperty] public partial Option<string>? AudioFormat { get; set; }
    [ObservableProperty] public partial Option<string>? ImageFormat { get; set; }
    [ObservableProperty] public partial Option<QualityPreset>? VideoPreset { get; set; }
    [ObservableProperty] public partial Option<QualityPreset>? AudioPreset { get; set; }
    [ObservableProperty] public partial Option<QualityPreset>? ImagePreset { get; set; }
    [ObservableProperty] public partial Option<int>? Concurrency { get; set; }
    [ObservableProperty] public partial bool HardwareAcceleration { get; set; }
    [ObservableProperty] public partial bool HistoryEnabled { get; set; }
    [ObservableProperty] public partial bool CleanTempOnStart { get; set; }
    [ObservableProperty] public partial bool Notifications { get; set; }
    [ObservableProperty] public partial bool ShowThumbnails { get; set; }
    [ObservableProperty] public partial string HardwareText { get; set; } = "Checking…";
    [ObservableProperty] public partial string EngineText { get; set; } = "";
    [ObservableProperty] public partial string? CleanupResult { get; set; }
    [ObservableProperty] public partial string LicenceText { get; set; } = "";
    [ObservableProperty] public partial bool IsPremium { get; set; }
    [ObservableProperty] public partial bool HardwareAllowed { get; set; }
    private string _hardwareInfo = "Checking…";

    public bool HardwareLocked => !HardwareAllowed;

    /// <summary>What the switch shows: off whenever the feature is locked, so it never claims to be on when it isn't.</summary>
    public bool HardwareToggle
    {
        get => HardwareAllowed && HardwareAcceleration;
        set { if (HardwareAllowed) HardwareAcceleration = value; else OnPropertyChanged(); }
    }

    partial void OnHardwareAllowedChanged(bool value)
    {
        OnPropertyChanged(nameof(HardwareLocked));
        OnPropertyChanged(nameof(HardwareToggle));
        UpdateHardwareText();
    }

    private void UpdateHardwareText() => HardwareText = HardwareAllowed
        ? _hardwareInfo
        : "Part of Premium. Encodes video on your graphics card, so your PC stays cool and responsive (far less processor work) and AV1 converts much faster. Free conversions use the processor instead." + (_hardwareInfo.StartsWith("No compatible", StringComparison.Ordinal) ? "" : " " + _hardwareInfo);

    public string OutputFolderText => OutputFolder ?? "Same folder as each original";
    public bool HasCustomOutputFolder => OutputFolder is not null;
    public string VersionText => $"Version {PackageInfo.Version}" + (PackageInfo.HasIdentity ? "" : " (development build)");
    public string DataFolder => App.AppDataRoot;
    public string StartupText => $"Started in {App.StartupTime.TotalMilliseconds:0} ms";

#if DEV_LICENSING
    public bool IsDevelopmentBuild => true;
#else
    public bool IsDevelopmentBuild => false;
#endif

    private void Load()
    {
        _loading = true;
        var s = _store.Current;
        Theme = ThemeOptions.First(o => o.Value == s.Theme);
        OutputFolder = s.DefaultOutputDirectory;
        VideoFormat = VideoFormatOptions.FirstOrDefault(o => o.Value == s.DefaultVideoFormat) ?? VideoFormatOptions[0];
        AudioFormat = AudioFormatOptions.FirstOrDefault(o => o.Value == s.DefaultAudioFormat) ?? AudioFormatOptions[0];
        ImageFormat = ImageFormatOptions.FirstOrDefault(o => o.Value == s.DefaultImageFormat) ?? ImageFormatOptions[0];
        VideoPreset = PresetOptions.First(o => o.Value == s.DefaultVideoPreset);
        AudioPreset = PresetOptions.First(o => o.Value == s.DefaultAudioPreset);
        ImagePreset = PresetOptions.First(o => o.Value == s.DefaultImagePreset);
        Concurrency = ConcurrencyOptions.FirstOrDefault(o => o.Value == s.MaxConcurrentJobs) ?? ConcurrencyOptions[0];
        HardwareAcceleration = s.HardwareAcceleration == HardwareAccelerationMode.Auto;
        HistoryEnabled = s.HistoryEnabled;
        CleanTempOnStart = s.CleanTempFilesOnStart;
        Notifications = s.NotifyWhenComplete;
        ShowThumbnails = s.ShowThumbnails;
        _loading = false;
        RefreshLicence();
        _ = LoadEngineInfoAsync();
    }

    private async Task LoadEngineInfoAsync()
    {
        try
        {
            var support = await _engine.GetEncoderSupportAsync();
            var hw = support.VerifiedHardware.ToList();
            var vendors = new List<string>();
            if (hw.Any(e => e.EndsWith("_amf", StringComparison.Ordinal))) vendors.Add("AMD");
            if (hw.Any(e => e.EndsWith("_nvenc", StringComparison.Ordinal))) vendors.Add("NVIDIA");
            if (hw.Any(e => e.EndsWith("_qsv", StringComparison.Ordinal))) vendors.Add("Intel");
            var codecs = new List<string>();
            if (hw.Any(e => e.StartsWith("h264", StringComparison.Ordinal))) codecs.Add("H.264");
            if (hw.Any(e => e.StartsWith("hevc", StringComparison.Ordinal))) codecs.Add("HEVC");
            if (hw.Any(e => e.StartsWith("av1", StringComparison.Ordinal))) codecs.Add("AV1");
            var text = vendors.Count == 0
                ? "No compatible graphics encoder was found. Software encoding is used."
                : $"{string.Join(" and ", vendors)} graphics encoder available for {string.Join(", ", codecs)}. Falls back to software automatically if it fails.";
            App.MainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                _hardwareInfo = text;
                UpdateHardwareText();
                EngineText = $"FFmpeg {_engine.Version} (LGPL build)";
            });
        }
        catch (EngineUnavailableException e)
        {
            App.MainWindow.DispatcherQueue.TryEnqueue(() => { HardwareText = e.Error.Message; EngineText = "Unavailable"; });
        }
    }

    private void RefreshLicence()
    {
        IsPremium = _entitlements.IsPremium;
        HardwareAllowed = _entitlements.IsAllowed(Feature.HardwareAcceleration);
        var s = _entitlements.State;
        LicenceText = s.IsPremium
            ? s.Source == LicenseSource.Development ? "Premium (simulated purchase, development build)" : "Premium. Thank you for your support."
            : s.Problem ?? "Free version";
    }

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (_loading) return;
        _store.Update(change);
    }

    partial void OnThemeChanged(Option<ThemePreference>? value)
    {
        if (value is null) return;
        Save(s => s with { Theme = value.Value });
        if (!_loading) App.MainWindow.ApplyTheme();
    }

    partial void OnOutputFolderChanged(string? value)
    {
        Save(s => s with { DefaultOutputDirectory = value });
        OnPropertyChanged(nameof(OutputFolderText));
        OnPropertyChanged(nameof(HasCustomOutputFolder));
    }

    partial void OnVideoFormatChanged(Option<string>? value) { if (value is not null) Save(s => s with { DefaultVideoFormat = value.Value }); }
    partial void OnAudioFormatChanged(Option<string>? value) { if (value is not null) Save(s => s with { DefaultAudioFormat = value.Value }); }
    partial void OnImageFormatChanged(Option<string>? value) { if (value is not null) Save(s => s with { DefaultImageFormat = value.Value }); }
    partial void OnVideoPresetChanged(Option<QualityPreset>? value) { if (value is not null) Save(s => s with { DefaultVideoPreset = value.Value }); }
    partial void OnAudioPresetChanged(Option<QualityPreset>? value) { if (value is not null) Save(s => s with { DefaultAudioPreset = value.Value }); }
    partial void OnImagePresetChanged(Option<QualityPreset>? value) { if (value is not null) Save(s => s with { DefaultImagePreset = value.Value }); }
    partial void OnConcurrencyChanged(Option<int>? value) { if (value is not null) Save(s => s with { MaxConcurrentJobs = value.Value }); }
    partial void OnHardwareAccelerationChanged(bool value) => SaveHardware(value);

    private void SaveHardware(bool value)
    {
        OnPropertyChanged(nameof(HardwareToggle));
        HardwareSave(value);
    }

    private void HardwareSave(bool value) => Save(s => s with { HardwareAcceleration = value ? HardwareAccelerationMode.Auto : HardwareAccelerationMode.Off });
    partial void OnHistoryEnabledChanged(bool value) => Save(s => s with { HistoryEnabled = value });
    partial void OnCleanTempOnStartChanged(bool value) => Save(s => s with { CleanTempFilesOnStart = value });
    partial void OnNotificationsChanged(bool value) => Save(s => s with { NotifyWhenComplete = value });
    partial void OnShowThumbnailsChanged(bool value) => Save(s => s with { ShowThumbnails = value });

    [RelayCommand]
    private async Task ChooseOutputFolderAsync()
    {
        var folder = await _pickers.PickFolderAsync();
        if (folder is not null) OutputFolder = folder;
    }

    [RelayCommand] private void ResetOutputFolder() => OutputFolder = null;

    [RelayCommand]
    private void CleanTempNow()
    {
        var removed = _temp.CleanupAbandoned(TimeSpan.Zero);
        App.Services.GetService(typeof(ThumbnailService)).As<ThumbnailService>()?.Clear();
        CleanupResult = removed == 0 ? "Nothing to clean up." : $"Removed {removed} temporary file(s).";
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (await _dialogs.ConfirmAsync("Clear conversion history?", "Your converted files are not deleted.", "Clear history", destructive: true))
            _history.Clear();
    }

    [RelayCommand] private void OpenDataFolder() => _shell.RevealInExplorer(App.AppDataRoot);
    [RelayCommand] private void OpenLogs() => _shell.RevealInExplorer(AppLog.Directory);
    [RelayCommand] private void ShowPremium() => _navigation.Navigate("premium");
    [RelayCommand] private Task RestoreAsync() => _entitlements.RefreshAsync();

    [RelayCommand]
    private void OpenLegal(string? file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Legal", file ?? "THIRD_PARTY_LICENSES.md");
        if (File.Exists(path))
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Services.SystemTools.Notepad) { ArgumentList = { path }, UseShellExecute = false })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }

#if DEV_LICENSING
    public IReadOnlyList<Option<PurchaseStatus>> DevOutcomes { get; } =
    [
        new("Succeeds", PurchaseStatus.Succeeded), new("User cancels", PurchaseStatus.Cancelled),
        new("Network error", PurchaseStatus.NetworkError), new("Store server error", PurchaseStatus.ServerError),
    ];

    private DevelopmentLicenseProvider? DevProvider => App.Services.GetService(typeof(ILicenseProvider)) as DevelopmentLicenseProvider;

    [ObservableProperty] public partial Option<PurchaseStatus>? DevOutcome { get; set; }
    [ObservableProperty] public partial bool DevOffline { get; set; }

    partial void OnDevOutcomeChanged(Option<PurchaseStatus>? value) { if (DevProvider is { } p && value is not null) p.NextPurchaseResult = value.Value; }
    partial void OnDevOfflineChanged(bool value) { if (DevProvider is { } p) p.SimulateOffline = value; }

    [RelayCommand]
    private async Task DevResetAsync()
    {
        DevProvider?.ResetOwnership();
        await _entitlements.RefreshAsync();
    }
#endif
}

internal static class ObjectExtensions
{
    public static T? As<T>(this object? o) where T : class => o as T;
}
