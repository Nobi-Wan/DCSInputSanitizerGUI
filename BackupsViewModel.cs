using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DcsSanitizer.Core;
using Microsoft.Win32;

namespace DCSInputSanitizerGUI;

/// <summary>One backup in the list.</summary>
public class BackupItem
{
    public BackupItem(BackupInfo info)
    {
        Info = info;
        Title = $"{info.Created:g}";
        Age = AgeText(DateTime.Now - info.Created);
        Detail = $"{info.BindingFiles} binding files · {SizeText(info.Bytes)}";
        Note = info.MadeBeforeRestore ? "Made automatically before a restore" : "";
    }

    public BackupInfo Info { get; }
    public string Title { get; }
    public string Age { get; }
    public string Detail { get; }
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
    public string FolderName => Info.Folder.Name;

    static string AgeText(TimeSpan t) =>
        t.TotalMinutes < 1 ? "just now"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min ago"
        : t.TotalDays < 1 ? $"{(int)t.TotalHours} h ago"
        : t.TotalDays < 2 ? "yesterday"
        : $"{(int)t.TotalDays} days ago";

    static string SizeText(long bytes) =>
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:0} KB" : $"{bytes / 1024.0 / 1024.0:0.0} MB";
}

public partial class BackupsViewModel : ObservableObject
{
    readonly DirectoryInfo inputDir;

    public ObservableCollection<BackupItem> Items { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(DeleteCommand), nameof(OpenFolderCommand))]
    private BackupItem? selected;

    [ObservableProperty] private string summary = "";
    [ObservableProperty] private string backupFolderText = "";
    [ObservableProperty] private bool isCustomFolder;

    /// <summary>True when something was restored; the main window rescans afterwards anyway.</summary>
    public bool Restored { get; private set; }

    public string InputPath => inputDir.FullName;

    public BackupsViewModel(DirectoryInfo inputDir)
    {
        this.inputDir = inputDir;
        Load();
    }

    void Load()
    {
        Items.Clear();
        foreach (var b in Sanitizer.GetBackups(inputDir))
            Items.Add(new BackupItem(b));

        long total = Items.Sum(i => i.Info.Bytes);
        Summary = Items.Count == 0
            ? "No backups yet. One is made automatically before every change."
            : $"{Items.Count} backup{(Items.Count == 1 ? "" : "s")} · {total / 1024.0 / 1024.0:0.0} MB in total";
        Selected = Items.FirstOrDefault();

        BackupFolderText = Sanitizer.GetBackupDir(inputDir).FullName;
        IsCustomFolder = !Sanitizer.IsDefaultBackupDir;
    }

    bool HasSelection() => Selected != null;

    // ----- Actions on the selected backup ---------------------------------

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void Restore()
    {
        var item = Selected!;
        var answer = MessageBox.Show(
            $"Replace your current bindings with the backup from {item.Title}?\n\n" +
            "Your current bindings are not lost: they are kept as a backup too, so you can switch back.\n\n" +
            "Close DCS before you continue.",
            "Restore backup", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            string safety = Sanitizer.RestoreBackup(inputDir, item.Info);
            Restored = true;
            MessageBox.Show($"Backup restored.\n\nYour previous bindings are in:\n{Path.GetFileName(safety)}",
                            "Restore done", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (IOException ex)
        {
            MessageBox.Show("The Input folder is in use. Close DCS (and any Explorer window showing that folder) and try again.\n\n" + ex.Message,
                            "Restore failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Restore failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        Load();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void Delete()
    {
        var item = Selected!;
        if (MessageBox.Show($"Delete the backup from {item.Title}?", "Delete backup",
                            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try { Sanitizer.DeleteBackup(item.Info); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Delete failed", MessageBoxButton.OK, MessageBoxImage.Error); }
        Load();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void OpenFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Selected!.Info.Folder.FullName}\"") { UseShellExecute = true });

    // ----- Backup folder ---------------------------------------------------

    [RelayCommand]
    void ChangeFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder for backups",
            InitialDirectory = Sanitizer.GetBackupDir(inputDir).FullName
        };
        if (dialog.ShowDialog() == true)
            SetFolder(dialog.FolderName);
    }

    [RelayCommand]
    void UseDefaultFolder() => SetFolder(null);

    void SetFolder(string? path)
    {
        // A backup folder inside an Input folder would copy itself and confuse DCS
        if (path != null && Sanitizer.FindInputDirectories().Append(inputDir).Any(d => Sanitizer.IsInside(path, d)))
        {
            MessageBox.Show("The backup folder must not be inside a DCS Input folder. Please choose another folder.",
                            "Backup folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var before = Items.Select(i => i.Info).ToList();

        // ... and a folder inside an existing backup would make moving that backup copy itself forever
        if (path != null && before.Any(b => Sanitizer.IsInside(path, b.Folder)))
        {
            MessageBox.Show("The backup folder must not be inside an existing backup. Please choose another folder.",
                            "Backup folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Sanitizer.BackupRoot = path;
        var settings = AppSettings.Load();
        settings.BackupFolder = path;
        try { settings.Save(); }
        catch (Exception ex) { MessageBox.Show("The setting could not be saved:\n" + ex.Message, "Backup folder", MessageBoxButton.OK, MessageBoxImage.Warning); }

        // Offer to move existing backups into the new folder
        var newFolder = Sanitizer.GetBackupDir(inputDir).FullName;
        var elsewhere = before.Where(b => !Sanitizer.SamePath(b.Folder.Parent!.FullName, newFolder)).ToList();
        if (elsewhere.Count > 0)
        {
            var answer = MessageBox.Show(
                $"Move the {elsewhere.Count} existing backup{(elsewhere.Count == 1 ? "" : "s")} to the new folder too?\n\n" +
                "If not, backups next to the Input folder stay in the list, but backups in a previously chosen folder are no longer shown.",
                "Backup folder", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                try
                {
                    Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
                    Sanitizer.MoveBackups(elsewhere, inputDir);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Moving backups failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    Mouse.OverrideCursor = null;
                }
            }
        }
        Load();
    }

    // ----- General actions -------------------------------------------------

    [RelayCommand]
    void CreateBackup()
    {
        try { Sanitizer.Backup(inputDir); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Backup failed", MessageBoxButton.OK, MessageBoxImage.Error); }
        Load();
    }

    [RelayCommand]
    void KeepNewest5()
    {
        var old = Items.Skip(5).ToList();
        if (old.Count == 0)
        {
            MessageBox.Show("There are 5 backups or fewer, nothing to clean up.", "Clean up",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"Delete the {old.Count} oldest backup{(old.Count == 1 ? "" : "s")} and keep the newest 5?",
                            "Clean up", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            foreach (var b in old)
                Sanitizer.DeleteBackup(b.Info);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Clean up failed", MessageBoxButton.OK, MessageBoxImage.Error); }
        Load();
    }
}
