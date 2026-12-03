using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ConvertStudio.Views;

public sealed partial class HistoryPage : Page
{
    public HistoryPage()
    {
        ViewModel = App.Services.GetRequiredService<HistoryViewModel>();
        InitializeComponent();
    }

    public HistoryViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel.Load();
        base.OnNavigatedTo(e);
    }

    private static HistoryItemViewModel? Item(object sender) => (sender as FrameworkElement)?.Tag as HistoryItemViewModel;

    private void OnOpen(object sender, RoutedEventArgs e) => ViewModel.OpenCommand.Execute(Item(sender));
    private void OnReveal(object sender, RoutedEventArgs e) => ViewModel.RevealCommand.Execute(Item(sender));
    private void OnRemove(object sender, RoutedEventArgs e) => ViewModel.RemoveCommand.Execute(Item(sender));
}
