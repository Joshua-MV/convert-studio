using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Queue;
using ConvertStudio.Services;
using ConvertStudio.ViewModels;
using ConvertStudio.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;

namespace ConvertStudio;

public sealed partial class MainWindow : Window
{
    private readonly EntitlementService _entitlements;
    private readonly QueueViewModel _queue;
    private readonly WorkspaceRegistry _workspaces;
    private bool _closingConfirmed;
    private bool _suppressSelection;

    private static readonly string[] AcceleratorTags = ["home", "video", "audio", "image", "compress", "queue", "history"];

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        ConfigureSize();

        var theme = App.Services.GetRequiredService<ThemeService>();
        theme.Apply(RootGrid);
        RootGrid.ActualThemeChanged += (_, _) => { UpdateCaptionButtons(); UpdatePremiumState(); };
        UpdateCaptionButtons();

        _entitlements = App.Services.GetRequiredService<EntitlementService>();
        _entitlements.Changed += () => DispatcherQueue.TryEnqueue(UpdatePremiumState);
        UpdatePremiumState();

        _queue = App.Services.GetRequiredService<QueueViewModel>();
        _queue.Attach(DispatcherQueue);
        _queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QueueViewModel.ActiveCount)) UpdateQueueBadge();
        };
        _workspaces = App.Services.GetRequiredService<WorkspaceRegistry>();

        App.Services.GetRequiredService<NavigationService>().NavigationRequested += Navigate;
        AppWindow.Closing += OnClosing;
        Activated += (_, e) =>
        {
            // Windows sends a final activation event while the window is closing; ignore it.
            if (_closingConfirmed) return;
            QueueViewModel.IsWindowActive = e.WindowActivationState != WindowActivationState.Deactivated;
            if (QueueViewModel.IsWindowActive) EnsureKeyboardFocus();
        };

        Navigate("home");
    }

    private void ConfigureSize()
    {
        var scale = (double)Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea.Width > 0 ? GetDpiScale() : 1.0;
        var area = DisplayArea.Primary.WorkArea;
        var width = (int)Math.Min(1320 * scale, area.Width * 0.9);
        var height = (int)Math.Min(860 * scale, area.Height * 0.9);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(900 * scale);
            p.PreferredMinimumHeight = (int)(620 * scale);
        }
    }

    private double GetDpiScale()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        return GetDpiForWindow(hwnd) / 96.0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    /// <summary>
    /// Keyboard shortcuts (Ctrl+O, Ctrl+1…7, Ctrl+Enter) only fire when something inside the window has focus.
    /// Right after launch nothing does, so give focus to the selected navigation item (without a focus outline).
    /// </summary>
    private void EnsureKeyboardFocus()
    {
        try
        {
            if (Content?.XamlRoot is not { } root) return;
            if (FocusManager.GetFocusedElement(root) is not null) return;
            // Pointer focus state: shortcuts work, but no focus rectangle appears around the item at launch.
            if (Nav.SelectedItem is NavigationViewItem item) item.Focus(FocusState.Pointer);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The window is closing; there is nothing to focus.
        }
    }

    /// <summary>Restores and focuses the window (used when a second launch is redirected here).</summary>
    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void UpdateCaptionButtons()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = dark ? Colors.White : Windows.UI.Color.FromArgb(255, 29, 28, 26);
        tb.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(24, 255, 255, 255) : Windows.UI.Color.FromArgb(16, 0, 0, 0);
        tb.ButtonHoverForegroundColor = tb.ButtonForegroundColor;
        tb.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(40, 255, 255, 255) : Windows.UI.Color.FromArgb(28, 0, 0, 0);
        tb.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(120, 255, 255, 255) : Windows.UI.Color.FromArgb(120, 0, 0, 0);
    }

    public void ApplyTheme() => App.Services.GetRequiredService<ThemeService>().Apply(RootGrid);

    private void UpdatePremiumState()
    {
        var premium = _entitlements.IsPremium;
        PremiumBadge.Visibility = premium ? Visibility.Visible : Visibility.Collapsed;
        PremiumItem.Content = premium ? "Premium" : "Get Premium";
        // Before purchase the item is the one coloured call to action in the navigation.
        if (premium) PremiumItem.ClearValue(Control.ForegroundProperty);
        else PremiumItem.Foreground = ThemeBrushes.Get("CsAccentTextBrush", RootGrid.ActualTheme);
        PremiumItem.FontWeight = premium ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold;
    }

    private void UpdateQueueBadge()
    {
        var n = _queue.ActiveCount;
        QueueBadge.Value = n;
        QueueBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ Navigation

    public void Navigate(string tag)
    {
        (Type page, object? param) = tag switch
        {
            "home" => (typeof(ConvertPage), (object?)WorkspaceMode.Home),
            "video" => (typeof(ConvertPage), WorkspaceMode.Video),
            "audio" => (typeof(ConvertPage), WorkspaceMode.Audio),
            "image" => (typeof(ConvertPage), WorkspaceMode.Image),
            "compress" => (typeof(ConvertPage), WorkspaceMode.Compress),
            "queue" => (typeof(QueuePage), null),
            "history" => (typeof(HistoryPage), null),
            "settings" => (typeof(SettingsPage), null),
            "premium" => (typeof(PremiumPage), null),
            _ => (typeof(ConvertPage), WorkspaceMode.Home),
        };
        if (ContentFrame.Content?.GetType() == page && Equals(CurrentTag, tag)) return;
        CurrentTag = tag;
        ContentFrame.Navigate(page, param);
        SelectNavItem(tag);
    }

    public string? CurrentTag { get; private set; }

    private void SelectNavItem(string tag)
    {
        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (item is null || Equals(Nav.SelectedItem, item)) return;
        _suppressSelection = true;
        Nav.SelectedItem = item;
        _suppressSelection = false;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressSelection) return;
        if (args.SelectedItemContainer?.Tag is string tag) Navigate(tag);
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e) { }

    private void OnNavAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        var index = sender.Key - Windows.System.VirtualKey.Number1;
        if (index >= 0 && index < AcceleratorTags.Length) Navigate(AcceleratorTags[index]);
        args.Handled = true;
    }

    private async void OnAddFilesAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        var vm = CurrentWorkspace ?? NavigateToWorkspace();
        await vm.AddFilesCommand.ExecuteAsync(null);
    }

    private ConvertViewModel? CurrentWorkspace => (ContentFrame.Content as ConvertPage)?.ViewModel;

    private ConvertViewModel NavigateToWorkspace()
    {
        Navigate("home");
        return _workspaces.Get(WorkspaceMode.Home);
    }

    // ------------------------------------------------------------------ Drag and drop (fallback for non-workspace pages)

    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to Convert";
    }

    private async void OnRootDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            var vm = CurrentWorkspace ?? NavigateToWorkspace();
            await vm.AddPathsAsync(paths);
        }
        finally
        {
            deferral.Complete();
        }
    }

    // ------------------------------------------------------------------ Closing

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closingConfirmed) return;
        args.Cancel = true;
        if (_queue.ActiveCount > 0)
        {
            var ok = await App.Services.GetRequiredService<DialogService>().ConfirmAsync(
                "Conversions are still running",
                $"{_queue.ActiveCount} conversion(s) haven't finished. If you quit now they'll be cancelled and no partial files will be kept.",
                "Quit and cancel", destructive: true);
            if (!ok) return;
        }
        _closingConfirmed = true;
        App.Services.GetRequiredService<NotificationService>().Unregister();
        await App.ShutdownAsync();
        Close();
    }
}
