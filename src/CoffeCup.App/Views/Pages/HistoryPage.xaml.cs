using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class HistoryPage : Page
{
    public HistoryPage(HistoryPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => viewModel.Activate();
        Unloaded += (_, _) => viewModel.Deactivate();
    }
}
