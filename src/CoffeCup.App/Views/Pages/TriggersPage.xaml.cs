using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class TriggersPage : Page
{
    public TriggersPage(TriggersPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
