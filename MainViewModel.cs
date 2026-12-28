using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DcsSanitizer.Core;

namespace DCSInputSanitizerGUI;

/// <summary>One card in the controller list on the left.</summary>
public class DeviceItem
{
    public required DeviceColumn Column { get; init; }
    public string Name => Column.Name;
    public required string Badge { get; init; }            // "OK", "New ID", "Unplugged"
    public required string BadgeBackground { get; init; }
    public required string BadgeForeground { get; init; }
    public required string Detail { get; init; }           // GUID or "Bindings in 5 modules"
}

public partial class MainViewModel : ObservableObject
{
    List<Device> devices = new();
    List<BindingFile> files = new();
    List<ModuleRow> allRows = new();

    public ObservableCollection<DirectoryInfo> InputDirs { get; } = new();
    public ObservableCollection<DeviceItem> ConnectedDevices { get; } = new();
    public ObservableCollection<DeviceItem> UnpluggedDevices { get; } = new();

    [ObservableProperty] private DirectoryInfo? selectedInputDir;
    [ObservableProperty] private List<DeviceColumn> columns = new();   // the window rebuilds the table columns when this changes
    [ObservableProperty] private List<ModuleRow> visibleRows = new();
    [ObservableProperty] private bool onlyProblems;
    [ObservableProperty] private bool showBanner;
    [ObservableProperty] private string bannerTitle = "";
    [ObservableProperty] private string bannerText = "";
    [ObservableProperty] private string repairButtonText = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string backupText = "";

    public MainViewModel()
    {
        foreach (var d in Sanitizer.FindInputDirectories())
            InputDirs.Add(d);

        if (InputDirs.Count == 0)
            StatusText = @"No DCS input folder found (Saved Games\DCS\Config\Input).";
        else
            SelectedInputDir = InputDirs[0];     // triggers the first scan
    }

    partial void OnSelectedInputDirChanged(DirectoryInfo? value) => Rescan();
    partial void OnOnlyProblemsChanged(bool value) => ApplyFilter();

    // ----- Scan -----------------------------------------------------------

    [RelayCommand]
    public void Rescan()
    {
        if (SelectedInputDir == null)
            return;

        try
        {
            devices = Sanitizer.GetDevices();
            files = Sanitizer.Scan(SelectedInputDir, devices);

            var cols = Sanitizer.BuildColumns(files, devices);
            allRows = Sanitizer.BuildRows(files, cols);
            Columns = cols;
            ApplyFilter();

            BuildDeviceList(cols);
            BuildBanner();

            StatusText = $"{files.Count} binding files in {allRows.Count} modules · {devices.Count} controllers · scanned {DateTime.Now:HH:mm}";
            var last = Sanitizer.ListBackups(SelectedInputDir).FirstOrDefault();
            BackupText = last == null ? "No backups yet" : $"Latest backup: {last.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Scan failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    void ShowBackups()
    {
        if (SelectedInputDir == null)
            return;

        new BackupsWindow(new BackupsViewModel(SelectedInputDir))
        {
            Owner = Application.Current.MainWindow
        }.ShowDialog();

        Rescan();   // a restore changes the bindings; a new backup changes the status bar
    }

    HelpWindow? helpWindow;

    [RelayCommand]
    void ShowHelp()
    {
        if (helpWindow != null)
        {
            helpWindow.Activate();   // already open: bring it to the front
            return;
        }
        helpWindow = new HelpWindow { Owner = Application.Current.MainWindow };
        helpWindow.Closed += (_, _) => helpWindow = null;
        helpWindow.Show();
    }

    void ApplyFilter() =>
        VisibleRows = OnlyProblems
            ? allRows.Where(r => r.Cells.Any(c => c is BindingStatus.Outdated or BindingStatus.Obsolete)).ToList()
            : allRows;

    void BuildDeviceList(List<DeviceColumn> cols)
    {
        ConnectedDevices.Clear();
        //
        UnpluggedDevices.Clear();

        foreach (var c in cols)
        {
            var mine = files.Where(f => Same(f.DeviceName, c.Name)).ToList();

            if (c.Device != null)
            {
                bool newId = mine.Any(f => f.Status == BindingStatus.Outdated);
                ConnectedDevices.Add(new DeviceItem
                {
                    Column = c,
                    Badge = newId ? "New ID" : "OK",
                    BadgeBackground = newId ? "#3A2A12" : "#163327",
                    BadgeForeground = newId ? "#F5B356" : "#5FD39C",
                    Detail = "{" + c.Device.InstanceGuid.ToString().ToUpperInvariant() + "}"
                });
            }
            else
            {
                int modules = mine.Select(f => f.Module).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                UnpluggedDevices.Add(new DeviceItem
                {
                    Column = c,
                    Badge = "Unplugged",
                    BadgeBackground = "#23272E",
                    BadgeForeground = "#A3ACB7",
                    Detail = $"Bindings in {modules} module{(modules == 1 ? "" : "s")}"
                });
            }
        }
    }

    void BuildBanner()
    {
        var outdated = files.Where(f => f.Status == BindingStatus.Outdated).ToList();
        ShowBanner = outdated.Count > 0;
        if (!ShowBanner)
            return;

        int controllers = outdated.Select(f => f.DeviceName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int modules = outdated.Select(f => f.Module).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        BannerTitle = controllers == 1 ? "1 controller has a new ID" : $"{controllers} controllers have a new ID";
        BannerText = $"{outdated.Count} binding files in {modules} modules still use the old ID. " +
                     "Move them to the new ID and DCS will find them again.";
        RepairButtonText = $"Repair {outdated.Count} files…";
    }

    // ----- Repair: show the plan in the repair dialog, then carry it out --

    [RelayCommand]
    void Repair()
    {
        if (SelectedInputDir == null)
            return;

        var plans = Sanitizer.PlanRepair(files, devices);
        if (plans.Count == 0)
            return;

        var dialog = new RepairWindow(new RepairViewModel(plans, SelectedInputDir))
        {
            Owner = Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            string backup = Sanitizer.Backup(SelectedInputDir);
            int n = Sanitizer.ExecuteRepair(plans);   // only the selected rows, with the chosen conflict option
            MessageBox.Show($"{n} file{(n == 1 ? "" : "s")} renamed.\n\nBackup: {backup}",
                            "Repair done", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Repair failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        Rescan();
    }

    // ----- Remove bindings of a controller that is not plugged in ---------

    [RelayCommand]
    void RemoveBindings(DeviceItem? item)
    {
        if (item == null || SelectedInputDir == null)
            return;

        var victims = files.Where(f => f.Status == BindingStatus.Obsolete && Same(f.DeviceName, item.Name)).ToList();
        int modules = victims.Select(f => f.Module).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var answer = MessageBox.Show(
            $"Delete the bindings of \"{item.Name}\" in {modules} modules?\n\n" +
            "Only do this if you no longer use this controller. A backup of the Input folder is made first.",
            "Remove bindings", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            string backup = Sanitizer.Backup(SelectedInputDir);
            int n = Sanitizer.Delete(victims);
            MessageBox.Show($"{n} files deleted.\n\nBackup: {backup}", "Done", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Remove failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        Rescan();
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}