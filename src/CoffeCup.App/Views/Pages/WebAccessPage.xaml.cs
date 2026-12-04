using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class WebAccessPage : Page
{
    public WebAccessPage(WebAccessPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
