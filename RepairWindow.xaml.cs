using System.Windows;

namespace DCSInputSanitizerGUI;

public partial class RepairWindow : Window
{
    public RepairWindow(RepairViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;

        // Setting DialogResult closes the window; ShowDialog() then returns that value.
        // Cancel / Esc is handled by IsCancel="True" on the Cancel button.
        vm.CloseRequested += ok => DialogResult = ok;
    }
}