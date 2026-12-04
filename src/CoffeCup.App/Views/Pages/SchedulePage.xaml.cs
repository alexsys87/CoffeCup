using System.Windows.Controls;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Views.Pages;

public partial class SchedulePage : Page
{
    public SchedulePage(SchedulePageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
