using System.Diagnostics;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Queue;
using ConvertStudio.Core.Settings;
using ConvertStudio.Services;
using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace ConvertStudio;

public partial class App : Application
{
    private static readonly Stopwatch StartupClock = Stopwatch.StartNew();
    private MainWindow? _window;

    private static App? _instance;

    public App()
    {
        _instance = this;
        InitializeComponent();
#if DEBUG
        // Development aid for UI review: --light starts in the light theme. Set here, before any page exists,
        // so every element resolves its theme brushes once, correctly.
        if (Environment.GetCommandLineArgs().Contains("--light")) RequestedTheme = ApplicationTheme.Light;
#endif
        UnhandledException += (_, e) =>
        {
            AppLog.Error($"Unhandled UI exception: {e.Message}\n{e.Exception}");
            e.Handled = true; // keep the app alive; the failing operation reports its own error
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    public static IServiceProvider Services { get; private set; } = null!;

    public static MainWindow MainWindow => ((App)Current)._window!;

    /// <summary>
    /// Where settings, history, presets, logs and temp files live. The Store version uses the package's own
    /// private folder (ApplicationData.LocalFolder): always writable, private to the app, and removed on
    /// uninstall. MSIX can refuse writes into a same-named %LOCALAPPDATA% folder that already exists from an
    /// earlier unpackaged install, which would otherwise make the app fail silently.
    /// </summary>
    public static string AppDataRoot { get; } = ResolveAppDataRoot();

    private static string ResolveAppDataRoot()
    {
        if (PackageInfo.HasIdentity)
        {
            try { return Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConvertStudio");
    }

    public static TimeSpan StartupTime { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Directory.CreateDirectory(AppDataRoot);
        AppLog.Initialize(AppDataRoot);

        Services = ConfigureServices();
        try
        {
            _window = new MainWindow();
        }
        catch (Exception e)
        {
            AppLog.Error($"Main window failed to start\n{e}");
            throw;
        }
        _window.Activate();
        StartupTime = StartupClock.Elapsed;
        AppLog.Info($"Window activated after {StartupTime.TotalMilliseconds:0} ms");

        HandleCommandLine(Environment.GetCommandLineArgs().Skip(1).ToArray());
        _ = WarmUpAsync();
    }

    /// <summary>
    /// Files passed on the command line (e.g. "Open with › Convert Studio" in Explorer) are added to the Convert page.
    /// Arguments are only ever treated as paths to existing files; nothing is executed.
    /// </summary>
    private async void HandleCommandLine(string[] args)
    {
        var self = Environment.ProcessPath;
        var files = args
            .Where(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a))
            .Where(a => self is null || !string.Equals(Path.GetFullPath(a), self, StringComparison.OrdinalIgnoreCase))
            .Take(500).ToList();
#if DEV_LICENSING
        // Development aid: run the simulated Store purchase through the normal entitlement flow.
        if (args.Contains("--dev-purchase")) await Services.GetRequiredService<EntitlementService>().PurchaseAsync();
#endif
#if DEBUG
        // Development aid for UI review: --page=queue opens a page directly.
        if (args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.Ordinal)) is { } page)
            _window!.Navigate(page["--page=".Length..]);
#endif
        if (files.Count == 0) return;
        var tag = _window!.CurrentTag is "video" or "audio" or "image" or "compress" ? _window.CurrentTag : "home";
        var mode = tag switch { "video" => WorkspaceMode.Video, "audio" => WorkspaceMode.Audio, "image" => WorkspaceMode.Image, "compress" => WorkspaceMode.Compress, _ => WorkspaceMode.Home };
        _ = Services.GetRequiredService<WorkspaceRegistry>().Get(mode).AddPathsAsync(files);
    }

    /// <summary>
    /// Called (on a background thread) when a second launch was redirected to this instance: bring the window
    /// forward and add any files it was opened with.
    /// </summary>
    public static void OnRedirectedActivation(Microsoft.Windows.AppLifecycle.AppActivationArguments e)
    {
        var paths = new List<string>();
        try
        {
            if (e.Data is Windows.ApplicationModel.Activation.IFileActivatedEventArgs files)
                paths.AddRange(files.Files.Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)));
            else if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch)
                paths.AddRange(CommandLine.Split(launch.Arguments ?? ""));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            AppLog.Warn("Couldn't read redirected activation: " + ex.GetType().Name);
        }

        var app = _instance;
        var window = app?._window;
        if (app is null || window is null) return;
        window.DispatcherQueue.TryEnqueue(() =>
        {
            window.BringToFront();
            // Development switches are only honoured on the first launch, never from a redirected one.
            app.HandleCommandLine(paths.Where(p => !p.StartsWith("--", StringComparison.Ordinal)).ToArray());
        });
    }

    private static IServiceProvider ConfigureServices()
    {
        var s = new ServiceCollection();
        var settings = new SettingsStore(AppDataRoot);
        var temp = new TempFileManager(AppDataRoot);
        // Single instance: nothing else is using the private scratch folder, so clear leftover thumbnails now.
        temp.ClearScratch(TimeSpan.Zero);
        var engine = new FfmpegEngine(Path.Combine(AppContext.BaseDirectory, "ffmpeg"), temp.AppTempDirectory, EngineManifest.Load());
        var history = new HistoryStore(AppDataRoot);

        s.AddSingleton(settings);
        s.AddSingleton(temp);
        s.AddSingleton(history);
        s.AddSingleton(new ConvertStudio.Core.Presets.PresetStore(AppDataRoot));
        s.AddSingleton<IMediaEngine>(engine);
        s.AddSingleton(new OutputPathResolver());
        s.AddSingleton(sp => new ConversionQueue(engine, sp.GetRequiredService<OutputPathResolver>(), temp, history, new QueueOptions
        {
            MaxConcurrency = () => settings.Current.EffectiveConcurrency,
            // GPU encoding needs both the user setting and the Premium entitlement; checked for every job.
            AllowHardwareAcceleration = () => settings.Current.HardwareAcceleration == HardwareAccelerationMode.Auto
                && sp.GetRequiredService<EntitlementService>().IsAllowed(Feature.HardwareAcceleration),
            HistoryEnabled = () => settings.Current.HistoryEnabled,
            Authorize = request => sp.GetRequiredService<EntitlementService>().CheckRequest(request),
        }));

        s.AddSingleton(EntitlementPolicy.LoadEmbedded());
        s.AddSingleton(LicenseProviderFactory.Create);
        s.AddSingleton<EntitlementService>();

        s.AddSingleton<NavigationService>();
        s.AddSingleton<DialogService>();
        s.AddSingleton<PickerService>();
        s.AddSingleton<ShellService>();
        s.AddSingleton<ThumbnailService>();
        s.AddSingleton<NotificationService>();
        s.AddSingleton<ThemeService>();

        s.AddSingleton<QueueViewModel>();
        s.AddSingleton<HistoryViewModel>();
        s.AddSingleton<SettingsViewModel>();
        s.AddSingleton<PremiumViewModel>();
        s.AddSingleton<WorkspaceRegistry>();
        return s.BuildServiceProvider();
    }

    /// <summary>Background start-up work, after the window is visible.</summary>
    private static async Task WarmUpAsync()
    {
        var settings = Services.GetRequiredService<SettingsStore>();
        var temp = Services.GetRequiredService<TempFileManager>();
        var engine = Services.GetRequiredService<IMediaEngine>();
        var entitlements = Services.GetRequiredService<EntitlementService>();

        await Task.Run(() =>
        {
            if (settings.Current.CleanTempFilesOnStart)
            {
                var removed = temp.CleanupAbandoned(TimeSpan.FromHours(12));
                if (removed > 0) AppLog.Info($"Removed {removed} leftover temporary file(s).");
            }
        });

        try
        {
            await engine.VerifyAsync();
            var support = await engine.GetEncoderSupportAsync();
            AppLog.Info($"Engine ready ({engine.Version}); hardware encoders: {string.Join(", ", support.VerifiedHardware)}");
        }
        catch (EngineUnavailableException e)
        {
            AppLog.Error("Media engine unavailable: " + e.Error.Category);
            MainWindow.DispatcherQueue.TryEnqueue(() => _ = Services.GetRequiredService<DialogService>().ShowErrorAsync(e.Error));
        }

        await entitlements.RefreshAsync();
    }

    public static async Task ShutdownAsync()
    {
        try
        {
            await Services.GetRequiredService<ConversionQueue>().DisposeAsync();
            Services.GetRequiredService<HistoryStore>().Dispose();
            Services.GetRequiredService<ThumbnailService>().Clear();
        }
        catch (Exception e)
        {
            AppLog.Error("Error during shutdown", e);
        }
    }
}
