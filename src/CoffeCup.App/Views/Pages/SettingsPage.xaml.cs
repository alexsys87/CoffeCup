using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class SettingsPage : Page
{
    public SettingsPage(SettingsPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
