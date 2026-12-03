using ConvertStudio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ConvertStudio.Views;

public sealed partial class PremiumPage : Page
{
    public PremiumPage()
    {
        ViewModel = App.Services.GetRequiredService<PremiumViewModel>();
        InitializeComponent();
    }

    public PremiumViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
    }

    public string StatusTitle(bool premium) => premium ? "Premium is active" : "Unlock everything, once";

    public bool CanBuy(bool busy, bool canPurchase) => !busy && canPurchase;
}
