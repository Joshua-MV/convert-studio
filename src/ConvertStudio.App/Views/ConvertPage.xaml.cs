using ConvertStudio.Core.History;
using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace ConvertStudio.Views;

public sealed partial class ConvertPage : Page
{
    public ConvertPage()
    {
        InitializeComponent();
    }

    public ConvertViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var mode = e.Parameter is WorkspaceMode m ? m : WorkspaceMode.Home;
        ViewModel = App.Services.GetRequiredService<WorkspaceRegistry>().Get(mode);
        base.OnNavigatedTo(e);
    }

    // ------------------------------------------------------------------ Drag and drop from Explorer

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems)) DragOverlay.Visibility = Visibility.Visible;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = ViewModel.IsCompress ? "Add to compress" : "Add to convert";
        e.DragUIOverride.IsGlyphVisible = true;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DragOverlay.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DragOverlay.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        IReadOnlyList<string> paths;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
        }
        finally
        {
            deferral.Complete();
        }
        await ViewModel.AddPathsAsync(paths);
    }

    // ------------------------------------------------------------------ Keyboard and list actions

    private async void OnConvertAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.CanConvert) await ViewModel.ConvertCommand.ExecuteAsync(null);
    }

    private void OnFileListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Delete) return;
        foreach (var item in FileList.SelectedItems.OfType<StagedFileViewModel>().ToList()) ViewModel.RemoveFile(item);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ Saved presets menu

    /// <summary>Rebuilds the Presets menu each time it opens, so it always reflects the saved list.</summary>
    private void OnPresetMenuOpening(object? sender, object e)
    {
        PresetMenu.Items.Clear();
        var presets = ViewModel.SavedPresets.ToList();
        if (presets.Count == 0)
        {
            PresetMenu.Items.Add(new MenuFlyoutItem { Text = "No saved presets yet", IsEnabled = false });
        }
        foreach (var preset in presets)
        {
            var item = new MenuFlyoutItem { Text = preset.Name, Icon = new FontIcon { Glyph = "" } };
            item.Click += (_, _) => ViewModel.ApplyPreset(preset);
            PresetMenu.Items.Add(item);
        }
        PresetMenu.Items.Add(new MenuFlyoutSeparator());
        PresetMenu.Items.Add(new MenuFlyoutItem
        {
            Text = "Save current settings as a preset…",
            Icon = new FontIcon { Glyph = "" },
            Command = ViewModel.SavePresetCommand,
        });
        if (presets.Count > 0)
        {
            var delete = new MenuFlyoutSubItem { Text = "Delete a preset", Icon = new FontIcon { Glyph = "" } };
            foreach (var preset in presets)
            {
                var item = new MenuFlyoutItem { Text = preset.Name };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, "Delete " + preset.Name);
                item.Click += async (_, _) => await ViewModel.DeletePresetAsync(preset);
                delete.Items.Add(item);
            }
            PresetMenu.Items.Add(delete);
        }
    }

    private void OnPresetGridLoaded(object sender, RoutedEventArgs e)
    {
        // Equal-width segments that exactly fill the track.
        if (PresetGrid.ItemsPanelRoot is ItemsWrapGrid panel && ViewModel.Presets.Count > 0 && PresetGrid.ActualWidth > 0)
            panel.ItemWidth = Math.Floor(PresetGrid.ActualWidth / ViewModel.Presets.Count);
    }

    private void OnOpenRecent(object sender, RoutedEventArgs e) =>
        ViewModel.OpenRecentCommand.Execute((sender as FrameworkElement)?.Tag as HistoryEntry);

    private void OnRevealRecent(object sender, RoutedEventArgs e) =>
        ViewModel.RevealRecentCommand.Execute((sender as FrameworkElement)?.Tag as HistoryEntry);
}
