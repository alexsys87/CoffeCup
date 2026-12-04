using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class DisplayPage : Page
{
    public DisplayPage(DisplayPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
