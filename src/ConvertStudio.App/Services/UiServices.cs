using System.Diagnostics;
using System.Reflection;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Media;
using ConvertStudio.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;

namespace ConvertStudio.Services;

/// <summary>Loads the FFmpeg integrity manifest compiled into the app (see tools/update-ffmpeg.ps1).</summary>
public static class EngineManifest
{
    public static IReadOnlyDictionary<string, string>? Load()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ConvertStudio.ffmpeg-manifest.json");
        if (s is null) return null;
        using var r = new StreamReader(s);
        return FfmpegEngine.ParseManifest(r.ReadToEnd());
    }
}

public sealed class NavigationService
{
    public event Action<string>? NavigationRequested;

    public void Navigate(string tag) => NavigationRequested?.Invoke(tag);
}

public sealed class DialogService
{
    private static XamlRoot Root => App.MainWindow.Content.XamlRoot;

    public async Task<ContentDialogResult> ShowAsync(string title, object content, string primary, string? secondary = null, string close = "Cancel",
        ContentDialogButton defaultButton = ContentDialogButton.Primary)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = title,
            Content = content is string text ? new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 } : content,
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary ?? "",
            CloseButtonText = close,
            DefaultButton = defaultButton,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            RequestedTheme = ((FrameworkElement)App.MainWindow.Content).ActualTheme,
        };
        return await dialog.ShowAsync();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirm, bool destructive = false)
    {
        var result = await ShowAsync(title, message, confirm, close: "Cancel", defaultButton: destructive ? ContentDialogButton.Close : ContentDialogButton.Primary);
        return result == ContentDialogResult.Primary;
    }

    /// <summary>Asks for a short piece of text (e.g. a preset name). Returns null if cancelled.</summary>
    public async Task<string?> PromptTextAsync(string title, string message, string placeholder, int maxLength, string confirm)
    {
        var box = new TextBox { PlaceholderText = placeholder, MaxLength = maxLength, Header = placeholder };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, placeholder);
        var panel = new StackPanel { Spacing = 12, MaxWidth = 420 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = title,
            Content = panel,
            PrimaryButtonText = confirm,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            RequestedTheme = ((FrameworkElement)App.MainWindow.Content).ActualTheme,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(box.Text);
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
    }

    /// <summary>Shows a friendly error with an expandable technical-details section.</summary>
    public async Task ShowErrorAsync(ConversionError error)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 460 };
        panel.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(error.TechnicalDetails))
        {
            panel.Children.Add(new Expander
            {
                Header = "Technical details",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new ScrollViewer
                {
                    MaxHeight = 200,
                    Content = new TextBlock
                    {
                        Text = error.TechnicalDetails,
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                },
            });
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = error.Title,
            Content = panel,
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            RequestedTheme = ((FrameworkElement)App.MainWindow.Content).ActualTheme,
        };
        await dialog.ShowAsync();
    }
}

/// <summary>Windows file and folder pickers. The user chooses exactly which files the app can see.</summary>
public sealed class PickerService
{
    private static nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);

    public async Task<IReadOnlyList<string>> PickFilesAsync(MediaKind? kind, bool multiple)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.VideosLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        IEnumerable<string> exts = kind switch
        {
            MediaKind.Video => SupportedInputs.VideoExtensions,
            MediaKind.Audio => SupportedInputs.AudioExtensions.Concat(SupportedInputs.VideoExtensions),
            MediaKind.Image => SupportedInputs.ImageExtensions,
            _ => SupportedInputs.All,
        };
        if (kind == MediaKind.Audio) picker.SuggestedStartLocation = PickerLocationId.MusicLibrary;
        if (kind == MediaKind.Image) picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        foreach (var e in exts.Distinct(StringComparer.OrdinalIgnoreCase)) picker.FileTypeFilter.Add(e);

        if (multiple)
        {
            var files = await picker.PickMultipleFilesAsync();
            return files?.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList() ?? [];
        }
        var file = await picker.PickSingleFileAsync();
        return file is null || string.IsNullOrEmpty(file.Path) ? [] : [file.Path];
    }

    public async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName, string description, string extension)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add(description, [extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}

/// <summary>Opens converted files and folders in Windows. Only ever opens media the app produced.</summary>
public sealed class ShellService
{
    private static readonly HashSet<string> OpenableExtensions =
        new(FormatCatalog.All.Select(f => f.Extension).Concat([".html", ".csv"]), StringComparer.OrdinalIgnoreCase);

    public bool OpenFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        // Never launch anything that could execute: only known media/report extensions are opened.
        if (!OpenableExtensions.Contains(Path.GetExtension(path))) return false;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Warn("Couldn't open file: " + e.GetType().Name);
            return false;
        }
    }

    public bool RevealInExplorer(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            // Full path to the real Explorer: a bare "explorer.exe" would search the current folder first.
            var psi = new ProcessStartInfo(SystemTools.Explorer) { UseShellExecute = false };
            // Windows paths can't contain quotes, so quoting is safe; it keeps names with commas intact.
            if (File.Exists(path)) psi.Arguments = $"/select,\"{path}\"";
            else if (Directory.Exists(path)) psi.Arguments = $"\"{path}\"";
            else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir)) psi.Arguments = $"\"{dir}\"";
            else return false;
            if (psi.Arguments.Contains('\0')) return false;
            Process.Start(psi)?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>Absolute paths to the few Windows tools the app launches, so they can't be hijacked by search order.</summary>
public static class SystemTools
{
    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static string Explorer => Path.Combine(WindowsDir, "explorer.exe");

    public static string Notepad => Path.Combine(Environment.SystemDirectory, "notepad.exe");
}

/// <summary>
/// Small preview images, generated by FFmpeg into the app's private temp folder (never next to the user's files).
/// Generated one at a time at low priority so importing many files doesn't load the PC.
/// </summary>
public sealed class ThumbnailService(IMediaEngine engine, TempFileManager temp, SettingsStore settings)
{
    private readonly SemaphoreSlim _gate = new(2, 2);
    private readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    public async Task<BitmapImage?> GetAsync(MediaInfo media, int size = 96)
    {
        if (!settings.Current.ShowThumbnails || media.PrimaryVideo is null && media.CoverArt is null) return null;
        string? path;
        lock (_lock) _cache.TryGetValue(media.FilePath, out path);
        if (path is null || !File.Exists(path))
        {
            await _gate.WaitAsync();
            try
            {
                path = temp.NewScratchFile(".png");
                if (!await engine.ExtractThumbnailAsync(media, path, size * 2)) return null;
                lock (_lock) _cache[media.FilePath] = path;
            }
            catch (Exception e) when (e is IOException or EngineUnavailableException)
            {
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }
        var bmp = new BitmapImage { DecodePixelWidth = size * 2, DecodePixelType = DecodePixelType.Logical };
        bmp.UriSource = new Uri(path);
        return bmp;
    }

    public void Clear()
    {
        lock (_lock)
        {
            foreach (var p in _cache.Values)
                try { File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _cache.Clear();
        }
    }
}

public sealed class ThemeService(SettingsStore settings)
{
    public void Apply(FrameworkElement root)
    {
        root.RequestedTheme = settings.Current.Theme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }
}

/// <summary>Windows notifications when conversions finish while the app is in the background.</summary>
public sealed class NotificationService(SettingsStore settings)
{
    private bool _registered;
    private bool _failed;

    public void Notify(string title, string message)
    {
        if (!settings.Current.NotifyWhenComplete || _failed) return;
        try
        {
            var manager = Microsoft.Windows.AppNotifications.AppNotificationManager.Default;
            if (!_registered)
            {
                manager.Register();
                _registered = true;
            }
            var notification = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            manager.Show(notification);
        }
        catch (Exception e)
        {
            _failed = true; // notifications are a nicety; never break conversions over them
            AppLog.Warn("Notifications unavailable: " + e.GetType().Name);
        }
    }

    public void Unregister()
    {
        if (!_registered) return;
        try { Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Unregister(); } catch { }
    }
}
