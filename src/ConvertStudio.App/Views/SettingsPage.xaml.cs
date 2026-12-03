using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ConvertStudio.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    // Built when the (lazily loaded) section itself loads, so it can never miss the moment it appears.
    private void OnDeveloperContentLoaded(object sender, RoutedEventArgs e)
    {
#if DEV_LICENSING
        BuildDeveloperSection();
#endif
    }

#if DEV_LICENSING
    /// <summary>Controls for the simulated Store. This code is not compiled into Release builds.</summary>
    private void BuildDeveloperSection()
    {
        if (DeveloperContent is null || DeveloperContent.Children.Count > 0) return;
        DeveloperContent.Children.Add(new TextBlock
        {
            Text = "Purchases are simulated with the development licence provider. No money is involved, and this section and provider do not exist in Release builds.",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CsCaptionStyle"],
        });
        var outcome = new ComboBox { Header = "Next simulated purchase result", ItemsSource = ViewModel.DevOutcomes, MinWidth = 260 };
        // Show the simulator's current setting (the page is rebuilt on every visit; the simulator is not).
        outcome.SelectedItem = ViewModel.DevOutcome ?? ViewModel.DevOutcomes[0];
        outcome.SelectionChanged += (_, _) => ViewModel.DevOutcome = outcome.SelectedItem as Option<Core.Licensing.PurchaseStatus>;
        DeveloperContent.Children.Add(outcome);
        var offline = new ToggleSwitch { Header = "Simulate offline", IsOn = ViewModel.DevOffline };
        offline.Toggled += (_, _) => ViewModel.DevOffline = offline.IsOn;
        DeveloperContent.Children.Add(offline);
        DeveloperContent.Children.Add(new Button { Content = "Reset simulated purchase", Command = ViewModel.DevResetCommand });
        DeveloperContent.Children.Add(new TextBlock
        {
            Text = ViewModel.StartupText,
            Style = (Style)Application.Current.Resources["CsCaptionStyle"],
        });
    }
#endif
}
