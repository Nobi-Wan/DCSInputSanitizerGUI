using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;
using DcsSanitizer.Core;

namespace DCSInputSanitizerGUI;

public partial class MainWindow : Window
{
    readonly MainViewModel vm = new();

    // Windows sends several device messages per plug-in; wait until they stop, then scan once
    readonly DispatcherTimer rescanTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = vm;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Columns))
                BuildColumns();
        };

        rescanTimer.Tick += (_, _) =>
        {
            rescanTimer.Stop();
            vm.RescanCommand.Execute(null);
        };

        BuildColumns();   // the first scan already ran in the ViewModel's constructor
    }

    // ----- Rescan automatically when a controller is plugged in or out ---

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DEVICECHANGE = 0x0219;
        if (msg == WM_DEVICECHANGE)
        {
            rescanTimer.Stop();
            rescanTimer.Start();
        }
        return IntPtr.Zero;
    }

    // ----- One table column per controller --------------------------------

    void BuildColumns()
    {
        ModuleGrid.Columns.Clear();
        ModuleGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Module",
            Binding = new Binding(nameof(ModuleRow.Module)),
            Width = new DataGridLength(1.3, DataGridLengthUnitType.Star)
        });

        var cellTemplate = (DataTemplate)FindResource("StatusCell");

        for (int i = 0; i < vm.Columns.Count; i++)
        {
            var col = vm.Columns[i];

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            // "none" makes the template show "—" for modules without bindings for this controller
            presenter.SetBinding(ContentPresenter.ContentProperty, new Binding($"Cells[{i}]") { TargetNullValue = "none" });
            presenter.SetValue(ContentPresenter.ContentTemplateProperty, cellTemplate);

            ModuleGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = col.IsConnected ? col.Name : col.Name + "\n(not connected)",
                CellTemplate = new DataTemplate { VisualTree = presenter },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        }
    }
}
