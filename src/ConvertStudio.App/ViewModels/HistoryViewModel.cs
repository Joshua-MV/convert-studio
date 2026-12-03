using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Reports;
using ConvertStudio.Core.Settings;
using ConvertStudio.Services;

namespace ConvertStudio.ViewModels;

public sealed class HistoryItemViewModel(HistoryEntry entry)
{
    public HistoryEntry Entry { get; } = entry;
    public string SourceName => Entry.SourceName;
    public string OutputName => Entry.OutputName ?? "—";
    public string Route => $"{Entry.SourceFormat}  →  {Entry.TargetFormat}";
    public string When => Format.Relative(Entry.CompletedAt);
    public string Folder => Entry.OutputFolder ?? "";
    public bool IsCompleted => Entry.Status == HistoryStatus.Completed;
    public bool IsFailed => Entry.Status == HistoryStatus.Failed;
    public bool OutputExists => Entry.OutputPath is not null && File.Exists(Entry.OutputPath);

    public override string ToString() => $"{OutputName}, {Route}, {StatusText}, {When}";

    public string StatusText => Entry.Status switch
    {
        HistoryStatus.Completed => "Done",
        HistoryStatus.Failed => "Failed" + (Entry.ErrorMessage is { } m ? $": {m}" : ""),
        _ => "Cancelled",
    };

    public string SizeText
    {
        get
        {
            if (Entry.OutputSize is not long o) return Format.Size(Entry.SourceSize);
            var saved = ReportExporter.SavedPercent(Entry);
            var change = saved is double s ? s >= 0.5 ? $"  ·  −{s:0}%" : s <= -0.5 ? $"  ·  +{-s:0}%" : "" : "";
            return $"{Format.Size(Entry.SourceSize)} → {Format.Size(o)}{change}";
        }
    }
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly HistoryStore _store;
    private readonly ShellService _shell;
    private readonly DialogService _dialogs;
    private readonly PickerService _pickers;
    private readonly EntitlementService _entitlements;
    private readonly SettingsStore _settings;
    private readonly NavigationService _navigation;

    public HistoryViewModel(HistoryStore store, ShellService shell, DialogService dialogs, PickerService pickers,
        EntitlementService entitlements, SettingsStore settings, NavigationService navigation)
    {
        _store = store;
        _shell = shell;
        _dialogs = dialogs;
        _pickers = pickers;
        _entitlements = entitlements;
        _settings = settings;
        _navigation = navigation;
        _store.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(Load);
    }

    public ObservableCollection<HistoryItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string SummaryText { get; set; } = "";

    public bool HistoryEnabled => _settings.Current.HistoryEnabled;
    public bool HistoryDisabled => !HistoryEnabled;
    public bool CanExport => _entitlements.IsPremium;

    partial void OnSearchChanged(string value) => Load();

    public void Load()
    {
        Items.Clear();
        try
        {
            foreach (var e in _store.GetRecent(1000, Search)) Items.Add(new HistoryItemViewModel(e));
        }
        catch (Microsoft.Data.Sqlite.SqliteException e) { AppLog.Error("Couldn't load history", e); }
        IsEmpty = Items.Count == 0;
        var completed = Items.Where(i => i.IsCompleted && i.Entry.OutputSize is not null).ToList();
        var saved = completed.Sum(i => i.Entry.SourceSize - i.Entry.OutputSize!.Value);
        SummaryText = Items.Count == 0 ? "" : $"{Items.Count} conversions" + (saved > 0 ? $"  ·  {Format.Size(saved)} saved in total" : "");
        OnPropertyChanged(nameof(HistoryEnabled));
        OnPropertyChanged(nameof(HistoryDisabled));
        OnPropertyChanged(nameof(CanExport));
    }

    [RelayCommand] private void Open(HistoryItemViewModel? item) => _shell.OpenFile(item?.Entry.OutputPath);
    [RelayCommand] private void Reveal(HistoryItemViewModel? item) => _shell.RevealInExplorer(item?.Entry.OutputPath ?? item?.Entry.SourcePath);

    [RelayCommand]
    private void Remove(HistoryItemViewModel? item)
    {
        if (item is not null) _store.Remove(item.Entry.Id);
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (Items.Count == 0) return;
        if (await _dialogs.ConfirmAsync("Clear conversion history?",
                "This removes the list of past conversions from Convert Studio. Your converted files are not deleted.", "Clear history", destructive: true))
            _store.Clear();
    }

    [RelayCommand]
    private async Task ExportAsync(string? kind)
    {
        if (!_entitlements.IsPremium)
        {
            _navigation.Navigate("premium");
            return;
        }
        var html = kind != "csv";
        var path = await _pickers.PickSaveFileAsync($"Convert Studio report {DateTime.Now:yyyy-MM-dd}",
            html ? "Web page" : "CSV spreadsheet", html ? ".html" : ".csv");
        if (path is null) return;
        try
        {
            var entries = Items.Select(i => i.Entry).ToList();
            await File.WriteAllTextAsync(path, html ? ReportExporter.ToHtml(entries, DateTimeOffset.Now) : ReportExporter.ToCsv(entries), System.Text.Encoding.UTF8);
            _shell.RevealInExplorer(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(new Core.Engine.ConversionError(Core.Engine.ErrorCategory.AccessDenied, "Couldn't save the report", e.Message));
        }
    }

    [RelayCommand] private void OpenSettings() => _navigation.Navigate("settings");
}
