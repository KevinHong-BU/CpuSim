using System.Windows;
using CpuSim.Desktop.ViewModels;

namespace CpuSim.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
