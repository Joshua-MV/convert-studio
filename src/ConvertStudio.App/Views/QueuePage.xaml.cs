using ConvertStudio.Services;
using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ConvertStudio.Views;

public sealed partial class QueuePage : Page
{
    /// <summary>Above this many files, the overall bar becomes one stacked bar instead of a segment per file.</summary>
    private const int MaxSegments = 40;

    public QueuePage()
    {
        ViewModel = App.Services.GetRequiredService<QueueViewModel>();
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnViewModelChanged;
            BuildSegments();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelChanged;
        ActualThemeChanged += (_, _) => BuildSegments();
    }

    public QueueViewModel ViewModel { get; }

    public string PauseGlyph(bool paused) => paused ? "" : "";

    public string PauseText(bool paused) => paused ? "Resume all" : "Pause all";

    private void OnGoConvert(object sender, RoutedEventArgs e) => App.Services.GetRequiredService<NavigationService>().Navigate("home");

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueueViewModel.Segments)) BuildSegments();
    }

    private Brush Res(string key) => ThemeBrushes.Get(key, ActualTheme);

    /// <summary>Draws the overall bar: green done, signal-orange converting (filled to its progress), striped red failed, grey waiting.</summary>
    private void BuildSegments()
    {
        var segments = ViewModel.Segments;
        SegmentBar.Children.Clear();
        SegmentBar.ColumnDefinitions.Clear();
        if (segments.Count == 0) return;

        if (segments.Count > MaxSegments)
        {
            // Stacked: one bar split by how many files are in each state.
            SegmentBar.ColumnSpacing = 0;
            var groups = new[] { SegmentKind.Done, SegmentKind.Converting, SegmentKind.Failed, SegmentKind.Waiting }
                .Select(k => (kind: k, count: segments.Count(s => s.Kind == k))).Where(g => g.count > 0).ToList();
            var bar = new Grid { CornerRadius = new CornerRadius(3) };
            for (var i = 0; i < groups.Count; i++)
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(groups[i].count, GridUnitType.Star) });
                var cell = new Border { Background = BrushFor(groups[i].kind) };
                Grid.SetColumn(cell, i);
                bar.Children.Add(cell);
            }
            SegmentBar.Children.Add(bar);
            return;
        }

        SegmentBar.ColumnSpacing = 4;
        for (var i = 0; i < segments.Count; i++)
        {
            SegmentBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var s = segments[i];
            FrameworkElement cell;
            if (s.Kind == SegmentKind.Converting)
            {
                var track = new Grid { CornerRadius = new CornerRadius(3), Background = Res("CsTrackBrush") };
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(s.Progress, 0, 1), GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - Math.Clamp(s.Progress, 0, 1), GridUnitType.Star) });
                track.Children.Add(new Border { Background = Res("CsAccentBrush") });
                cell = track;
            }
            else cell = new Border { CornerRadius = new CornerRadius(3), Background = BrushFor(s.Kind) };
            Grid.SetColumn(cell, i);
            SegmentBar.Children.Add(cell);
        }
    }

    private Brush BrushFor(SegmentKind kind) => kind switch
    {
        SegmentKind.Done => Res("CsSuccessBrush"),
        SegmentKind.Converting => Res("CsAccentBrush"),
        SegmentKind.Failed => Res("CsDangerBrush"),
        _ => Res("CsBorderStrongBrush"),
    };
}
