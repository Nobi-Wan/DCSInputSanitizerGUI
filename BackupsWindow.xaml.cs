using System.Windows;

namespace DCSInputSanitizerGUI;

public partial class BackupsWindow : Window
{
    public BackupsWindow(BackupsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
