using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DcsSanitizer.Core;

namespace DCSInputSanitizerGUI;

/// <summary>One module row in the repair dialog. Writes the user's choices straight into its RenamePlan.</summary>
public partial class RepairItem : ObservableObject
{
    readonly Action changed;

    public RenamePlan Plan { get; }

    public RepairItem(RenamePlan plan, Action changed)
    {
        Plan = plan;
        this.changed = changed;

        if (IsConflict && plan.TargetPath != null)
        {
            var existing = new FileInfo(plan.TargetPath);
            OldLabel = $"My old bindings (edited {plan.Source.File.LastWriteTime:dd.MM.yyyy})";
            NewLabel = $"DCS's new file ({existing.LastWriteTime:dd.MM.yyyy})";
        }

        IsSelected = plan.Selected;
        KeepOld = plan.OverwriteExisting;
    }

    public string Module => Plan.Source.Module;
    public bool IsConflict => Plan.Problem == PlanProblem.TargetExists;
    public bool IsAmbiguous => Plan.Problem == PlanProblem.Ambiguous;
    public bool CanSelect => Plan.CanExecute;

    public string OldLabel { get; } = "";
    public string NewLabel { get; } = "";

    public string StatusText => IsAmbiguous ? "Rename by hand" : IsConflict ? "Needs a choice" : "Ready";
    public string StatusColor => IsAmbiguous ? "#9AA3AE" : IsConflict ? "#F5B356" : "#5FD39C";
    public string RowBackground => IsConflict ? "#2A2214" : "Transparent";

    public string? Note =>
        IsAmbiguous ? "Several connected controllers have this name, so it's unclear which one these bindings belong to."
        : IsConflict ? "DCS has already created a file for the new ID. Which one should DCS use?"
        : null;
    public bool HasNote => Note != null;

    public string? OlderCopiesText => Plan.OlderCopies.Count switch
    {
        0 => null,
        1 => "1 older copy stays untouched",
        var n => $"{n} older copies stay untouched"
    };
    public bool HasOlderCopies => OlderCopiesText != null;

    [ObservableProperty] private bool isSelected;
    partial void OnIsSelectedChanged(bool value)
    {
        Plan.Selected = value;
        changed();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepDcs))]
    private bool keepOld;
    partial void OnKeepOldChanged(bool value)
    {
        Plan.OverwriteExisting = value;
        changed();
    }

    public bool KeepDcs
    {
        get => !KeepOld;
        set => KeepOld = !value;
    }
}

/// <summary>All rows for one controller, with its old -> new ID.</summary>
/// <summary>All rows for one controller, with its old -> new ID.</summary>
public class RepairGroup
{
    public RepairGroup(RenamePlan first, List<RepairItem> items)
    {
        Items = items;
        Title = first.Target?.ProductName ?? first.Source.DeviceName;

        string oldId = first.Source.Id is Guid g ? Full(g) : "?";
        string newId = first.Target == null ? "? (several controllers with this name)" : Full(first.Target.InstanceGuid);
        GuidLine = $"Old ID: {oldId}\nNew ID: {newId}";

        CountText = items.Count == 1 ? "1 module" : $"{items.Count} modules";
    }

    public string Title { get; }
    public string GuidLine { get; }
    public string CountText { get; }
    public List<RepairItem> Items { get; }

    static string Full(Guid g) => "{" + g.ToString().ToUpperInvariant() + "}";
}

public partial class RepairViewModel : ObservableObject
{
    public List<RenamePlan> Plans { get; }
    public List<RepairGroup> Groups { get; }
    public string BackupText { get; }

    [ObservableProperty] private string repairButtonText = "";
    [ObservableProperty] private bool canRepair;

    /// <summary>true = Repair, false = Cancel</summary>
    public event Action<bool>? CloseRequested;

    public RepairViewModel(List<RenamePlan> plans, DirectoryInfo inputDir)
    {
        Plans = plans;
        BackupText = $"A backup is made first:\n{inputDir.Name}-backup-{DateTime.Now:yyyy-MM-dd--HH-mm}…";

        Groups = plans
            .GroupBy(p => p.Target?.InstanceGuid.ToString() ?? "?" + p.Source.DeviceName.ToUpperInvariant())
            .Select(g => new RepairGroup(
                g.First(),
                g.Select(p => new RepairItem(p, Recount))
                 .OrderBy(i => i.Module, StringComparer.OrdinalIgnoreCase)
                 .ToList()))
            .ToList();

        Recount();
    }

    /// <summary>Files that will actually be renamed with the current choices.</summary>
    public int FilesToRename => Plans.Count(p =>
        p.Selected && p.CanExecute && (p.Problem != PlanProblem.TargetExists || p.OverwriteExisting));

    void Recount()
    {
        int n = FilesToRename;
        RepairButtonText = n == 1 ? "Repair 1 file" : $"Repair {n} files";
        CanRepair = n > 0;
    }

    [RelayCommand]
    void Repair() => CloseRequested?.Invoke(true);
}
