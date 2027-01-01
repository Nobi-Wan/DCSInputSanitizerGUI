using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using SharpDX.DirectInput;

namespace DcsSanitizer.Core;

// ---------------------------------------------------------------------------
// Data the GUI (or the console tool) displays
// ---------------------------------------------------------------------------

public enum BindingStatus { Valid, Outdated, Obsolete, Unknown }

/// <summary>A connected game controller.</summary>
public record Device(string ProductName, Guid InstanceGuid)
{
    // Same format the console tool writes to CurrentDevices.json
    public override string ToString() => $"{ProductName} {{{InstanceGuid}}}";
}

/// <summary>One "&lt;Device&gt; {GUID}.diff.lua" file in &lt;Module&gt;\joystick.</summary>
public record BindingFile(string Module, FileInfo File, string DeviceName, Guid? Id, BindingStatus Status);

/// <summary>A column of the module table: a connected device, or a device that is not plugged in.</summary>
public record DeviceColumn(string Name, Device? Device)
{
    public bool IsConnected => Device != null;
}

/// <summary>A row of the module table. Cells[i] belongs to Columns[i]; null = no bindings.</summary>
public record ModuleRow(string Module, List<BindingStatus?> Cells);

/// <summary>One backup folder next to the Input folder.</summary>
public record BackupInfo(DirectoryInfo Folder, DateTime Created, int BindingFiles, long Bytes, bool MadeBeforeRestore, string Suffix);

public enum PlanProblem { None, TargetExists, Ambiguous }

/// <summary>One planned rename: old GUID file -> new GUID file. A list of these is the "dry run".</summary>
public class RenamePlan
{
    public required BindingFile Source { get; init; }
    public Device? Target { get; init; }
    public string? TargetPath { get; init; }
    public PlanProblem Problem { get; init; }

    /// <summary>Further outdated files for the same device/module; they are left untouched.</summary>
    public List<BindingFile> OlderCopies { get; init; } = new();

    /// <summary>Checkbox in the repair dialog.</summary>
    public bool Selected { get; set; } = true;

    /// <summary>Only matters when Problem == TargetExists: true = "my old bindings", false = "DCS defaults".</summary>
    public bool OverwriteExisting { get; set; } = true;

    public bool CanExecute => Problem != PlanProblem.Ambiguous && Target != null && TargetPath != null;
    public string TargetName => TargetPath == null ? "" : Path.GetFileName(TargetPath);
}

// ---------------------------------------------------------------------------
// The logic (formerly Program.cs) - no Console output, only data in and out
// ---------------------------------------------------------------------------

public static class Sanitizer
{
    const string Ext = ".diff.lua";
    const string SnapshotFile = "CurrentDevices.json";

    // ----- Devices --------------------------------------------------------

    public static List<Device> GetDevices()
    {
        using var directInput = new DirectInput();
        return directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
            .Select(d => new Device(d.ProductName.TrimEnd('\0', ' '), d.InstanceGuid))
            .ToList();
    }

    // ----- Folders --------------------------------------------------------

    /// <summary>Saved Games\DCS\Config\Input and/or Saved Games\DCS.openbeta\Config\Input, whichever exist.</summary>
    public static List<DirectoryInfo> FindInputDirectories()
    {
        string savedGames = KnownFolders.SavedGames();
        var result = new List<DirectoryInfo>();
        foreach (var install in new[] { "DCS", "DCS.openbeta" })
        {
            var d = new DirectoryInfo(Path.Combine(savedGames, install, "Config", "Input"));
            if (d.Exists) result.Add(d);
        }
        return result;
    }

    // ----- Scan -----------------------------------------------------------

    public static List<BindingFile> Scan(DirectoryInfo inputDir, IReadOnlyList<Device> devices)
    {
        var result = new List<BindingFile>();
        foreach (var module in inputDir.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var joy = new DirectoryInfo(Path.Combine(module.FullName, "joystick"));
            if (!joy.Exists)
                continue;

            foreach (var f in joy.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (!f.Name.EndsWith(Ext, StringComparison.OrdinalIgnoreCase))
                    continue;

                var (name, id) = ParseName(f.Name[..^Ext.Length]);
                result.Add(new BindingFile(module.Name, f, name, id, Classify(name, id, devices)));
            }
        }
        return result;
    }

    // "Throttle - HOTAS Warthog {CAE96720-C1AE-11e8-8001-444553540000}" -> name + GUID
    static (string Name, Guid? Id) ParseName(string stem)
    {
        int open = stem.LastIndexOf('{');
        int close = stem.LastIndexOf('}');
        if (open < 0 || close < open)
            return (stem.Trim(), null);

        Guid? id = Guid.TryParse(stem[open..(close + 1)], out var g) ? g : null;
        return (stem[..open].Trim(), id);
    }

    static BindingStatus Classify(string name, Guid? id, IReadOnlyList<Device> devices)
    {
        if (id is null)
            return BindingStatus.Unknown;

        var sameName = devices.Where(d => SameName(d.ProductName, name)).ToList();
        if (sameName.Count == 0)
            return BindingStatus.Obsolete;

        return sameName.Any(d => d.InstanceGuid == id) ? BindingStatus.Valid : BindingStatus.Outdated;
    }

    static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ----- Table for the main window -------------------------------------

    /// <summary>Columns: connected devices first, then devices that only have old files (not plugged in).</summary>
    public static List<DeviceColumn> BuildColumns(IReadOnlyList<BindingFile> files, IReadOnlyList<Device> devices)
    {
        var cols = devices.Select(d => new DeviceColumn(d.ProductName, d)).ToList();
        foreach (var name in files.Where(f => f.Status == BindingStatus.Obsolete)
                                  .Select(f => f.DeviceName)
                                  .Distinct(StringComparer.OrdinalIgnoreCase)
                                  .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            cols.Add(new DeviceColumn(name, null));
        return cols;
    }

    public static List<ModuleRow> BuildRows(IReadOnlyList<BindingFile> files, IReadOnlyList<DeviceColumn> columns)
    {
        var rows = new List<ModuleRow>();
        foreach (var module in files.GroupBy(f => f.Module, StringComparer.OrdinalIgnoreCase))
        {
            var cells = new List<BindingStatus?>();
            foreach (var col in columns)
            {
                var mine = module.Where(f => f.Status != BindingStatus.Unknown && SameName(f.DeviceName, col.Name)).ToList();
                if (mine.Count == 0)
                    cells.Add(null);
                else if (col.Device != null && mine.Any(f => f.Id == col.Device.InstanceGuid))
                    cells.Add(BindingStatus.Valid);
                else
                    cells.Add(mine[0].Status);
            }
            rows.Add(new ModuleRow(module.Key, cells));
        }
        return rows;
    }

    // ----- Repair: plan (= dry run) and execute ---------------------------

    public static List<RenamePlan> PlanRepair(IReadOnlyList<BindingFile> files, IReadOnlyList<Device> devices)
    {
        // Learn how DCS spells each connected device's file name from files that are already valid
        var knownStems = new Dictionary<Guid, string>();
        foreach (var f in files.Where(f => f.Status == BindingStatus.Valid && f.Id != null))
            knownStems.TryAdd(f.Id!.Value, f.File.Name[..^Ext.Length]);

        var plans = new List<RenamePlan>();
        var outdated = files.Where(f => f.Status == BindingStatus.Outdated);

        foreach (var group in outdated.GroupBy(f => (f.Module.ToUpperInvariant(), f.DeviceName.ToUpperInvariant())))
        {
            var ordered = group.OrderByDescending(f => f.File.LastWriteTimeUtc).ToList();
            var source = ordered[0];
            var candidates = devices.Where(d => SameName(d.ProductName, source.DeviceName)).ToList();

            if (candidates.Count != 1)
            {
                plans.Add(new RenamePlan { Source = source, Problem = PlanProblem.Ambiguous, Selected = false, OlderCopies = ordered.Skip(1).ToList() });
                continue;
            }

            var device = candidates[0];
            string stem = knownStems.TryGetValue(device.InstanceGuid, out var known)
                ? known
                : $"{source.DeviceName} {DcsGuid(device.InstanceGuid)}";
            string targetPath = Path.Combine(source.File.DirectoryName!, stem + Ext);

            plans.Add(new RenamePlan
            {
                Source = source,
                Target = device,
                TargetPath = targetPath,
                Problem = File.Exists(targetPath) ? PlanProblem.TargetExists : PlanProblem.None,
                OlderCopies = ordered.Skip(1).ToList()
            });
        }
        return plans;
    }

    /// <summary>Carries out the selected plans. Make a Backup() first. Returns the number of renamed files.</summary>
    public static int ExecuteRepair(IEnumerable<RenamePlan> plans)
    {
        int done = 0;
        foreach (var p in plans.Where(p => p.Selected && p.CanExecute))
        {
            if (File.Exists(p.TargetPath))
            {
                if (!p.OverwriteExisting)
                    continue;               // user chose "keep DCS defaults"
                File.Delete(p.TargetPath!);
            }
            p.Source.File.MoveTo(p.TargetPath!);
            done++;
        }
        return done;
    }

    /// <summary>Deletes binding files (for "remove obsolete/outdated"). Make a Backup() first.</summary>
    public static int Delete(IEnumerable<BindingFile> files)
    {
        int done = 0;
        foreach (var f in files)
        {
            f.File.Delete();
            done++;
        }
        return done;
    }

    // DCS spells GUIDs like {CAE96720-C1AE-11e8-8001-444553540000}: first two groups upper case
    static string DcsGuid(Guid g)
    {
        var p = g.ToString("D").Split('-');
        return $"{{{p[0].ToUpperInvariant()}-{p[1].ToUpperInvariant()}-{p[2]}-{p[3]}-{p[4]}}}";
    }

    // ----- Backups --------------------------------------------------------

    /// <summary>
    /// Folder for new backups. null or empty = next to the Input folder (default).
    /// The GUI sets this from its settings at startup.
    /// </summary>
    public static string? BackupRoot { get; set; }

    /// <summary>The folder new backups of this Input folder go to.</summary>
    public static DirectoryInfo GetBackupDir(DirectoryInfo inputDir) =>
        string.IsNullOrWhiteSpace(BackupRoot) ? inputDir.Parent! : new DirectoryInfo(BackupRoot);

    public static bool IsDefaultBackupDir => string.IsNullOrWhiteSpace(BackupRoot);

    /// <summary>
    /// Next to the Input folder backups are called "Input-backup-...". In a folder of your choice
    /// the install is added ("DCS-Input-backup-...", "DCS.openbeta-Input-backup-...") so both can share it.
    /// </summary>
    static string BackupPrefix(DirectoryInfo inputDir, DirectoryInfo folder)
    {
        if (SamePath(folder.FullName, inputDir.Parent!.FullName))
            return inputDir.Name + "-backup-";
        string install = inputDir.Parent?.Parent?.Name ?? "DCS";
        return install + "-" + inputDir.Name + "-backup-";
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>True if path is the folder itself or somewhere inside it.</summary>
    public static bool IsInside(string path, DirectoryInfo folder)
    {
        string p = Path.GetFullPath(path).TrimEnd('\\', '/') + "\\";
        string f = Path.GetFullPath(folder.FullName).TrimEnd('\\', '/') + "\\";
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Copies the whole Input folder into the backup folder. Returns the backup's path.</summary>
    public static string Backup(DirectoryInfo inputDir)
    {
        var folder = GetBackupDir(inputDir);
        if (IsInside(folder.FullName, inputDir))
            throw new InvalidOperationException("The backup folder must not be inside the DCS Input folder.");

        folder.Create();
        string target = Path.Combine(folder.FullName, BackupPrefix(inputDir, folder) + DateTime.Now.ToString("yyyy-MM-dd--HH-mm-ss"));
        CopyDirectory(inputDir, new DirectoryInfo(target));
        return target;
    }

    public static List<DirectoryInfo> ListBackups(DirectoryInfo inputDir) =>
        GetBackups(inputDir).Select(b => b.Folder).ToList();

    /// <summary>
    /// All backups of this Input folder, newest first: those next to the Input folder
    /// and those in the chosen backup folder.
    /// </summary>
    public static List<BackupInfo> GetBackups(DirectoryInfo inputDir)
    {
        var result = new List<BackupInfo>();
        if (inputDir.Parent == null)
            return result;

        var folders = new List<DirectoryInfo> { inputDir.Parent };
        var chosen = GetBackupDir(inputDir);
        if (!SamePath(chosen.FullName, inputDir.Parent.FullName))
            folders.Add(chosen);

        foreach (var folder in folders.Where(f => f.Exists))
        {
            string prefix = BackupPrefix(inputDir, folder);
            foreach (var dir in folder.EnumerateDirectories(prefix + "*"))
            {
                string suffix = dir.Name[prefix.Length..];
                var created = ParseBackupDate(suffix) ?? dir.CreationTime;
                bool beforeRestore = suffix.EndsWith(BeforeRestoreSuffix, StringComparison.OrdinalIgnoreCase);

                int bindings = 0;
                long bytes = 0;
                foreach (var f in dir.EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
                {
                    bytes += f.Length;
                    if (f.Name.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(f.Directory?.Name, "joystick", StringComparison.OrdinalIgnoreCase))
                        bindings++;
                }
                result.Add(new BackupInfo(dir, created, bindings, bytes, beforeRestore, suffix));
            }
        }
        return result.OrderByDescending(b => b.Created).ToList();
    }

    /// <summary>Moves backups into the current backup folder. Works across drives (copy + delete). Returns how many were moved.</summary>
    public static int MoveBackups(IEnumerable<BackupInfo> backups, DirectoryInfo inputDir)
    {
        var folder = GetBackupDir(inputDir);
        folder.Create();
        string prefix = BackupPrefix(inputDir, folder);
        int moved = 0;

        foreach (var b in backups)
        {
            if (SamePath(b.Folder.Parent!.FullName, folder.FullName))
                continue;
            if (IsInside(folder.FullName, b.Folder))
                continue;   // never move a backup into a folder inside itself (it would copy itself forever)
            string target = Path.Combine(folder.FullName, prefix + b.Suffix);
            if (Directory.Exists(target))
                continue;

            try
            {
                Directory.Move(b.Folder.FullName, target);          // same drive: instant
            }
            catch (IOException)
            {
                // other drive: copy, then delete the original
                try
                {
                    CopyDirectory(b.Folder, new DirectoryInfo(target));
                }
                catch
                {
                    TryDelete(target);   // no half-copied backups; the original stays where it was
                    throw;
                }
                b.Folder.Delete(true);
            }
            moved++;
        }
        return moved;
    }

    const string BeforeRestoreSuffix = "-before-restore";

    // New format: 2026-12-14--19-43-05 ; old console tool: 26-12-14--07-43-05 (12-hour clock)
    static DateTime? ParseBackupDate(string suffix)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var none = System.Globalization.DateTimeStyles.None;
        if (suffix.Length >= 20 && DateTime.TryParseExact(suffix[..20], "yyyy-MM-dd--HH-mm-ss", inv, none, out var d1))
            return d1;
        if (suffix.Length >= 18 && DateTime.TryParseExact(suffix[..18], "yy-MM-dd--hh-mm-ss", inv, none, out var d2))
            return d2;
        return null;
    }

    /// <summary>
    /// Replaces the Input folder with a backup. The current Input folder is not deleted:
    /// it is renamed to "Input-backup-&lt;now&gt;-before-restore" (a rename is instant and can't fail halfway),
    /// so a restore can be undone. If a backup folder of your own is set, that safety copy is then
    /// moved there, so the Config folder stays clean. Returns the safety copy's final path.
    /// Fails if DCS is running and has files open.
    /// </summary>
    public static string RestoreBackup(DirectoryInfo inputDir, BackupInfo backup)
    {
        string staging = inputDir.FullName + "-restoring";
        if (Directory.Exists(staging))
            Directory.Delete(staging, true);

        // 1. copy the backup next to the Input folder (slow part, nothing changed yet)
        try
        {
            CopyDirectory(backup.Folder, new DirectoryInfo(staging));
        }
        catch
        {
            TryDelete(staging);   // don't leave a half-copied folder behind
            throw;
        }

        // 2. swap: current Input -> safety copy, copy -> Input (two fast renames)
        string suffix = DateTime.Now.ToString("yyyy-MM-dd--HH-mm-ss") + BeforeRestoreSuffix;
        string safety = inputDir.FullName + "-backup-" + suffix;
        try
        {
            Directory.Move(inputDir.FullName, safety);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
        try
        {
            Directory.Move(staging, inputDir.FullName);
        }
        catch
        {
            Directory.Move(safety, inputDir.FullName);   // put the original back
            TryDelete(staging);
            throw;
        }
        inputDir.Refresh();

        // 3. the restore is complete; now move the safety copy to the chosen backup folder.
        //    If that fails, it simply stays next to the Input folder - nothing is lost.
        if (!IsDefaultBackupDir)
        {
            try
            {
                var info = new BackupInfo(new DirectoryInfo(safety), DateTime.Now, 0, 0, true, suffix);
                if (MoveBackups(new[] { info }, inputDir) == 1)
                    safety = Path.Combine(GetBackupDir(inputDir).FullName, BackupPrefix(inputDir, GetBackupDir(inputDir)) + suffix);
            }
            catch (Exception)
            {
                // keep it where it is
            }
        }
        return safety;
    }

    static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception) { /* best effort */ }
    }

    public static void DeleteBackup(BackupInfo backup) => backup.Folder.Delete(true);

    static void CopyDirectory(DirectoryInfo source, DirectoryInfo target)
    {
        target.Create();
        foreach (var f in source.EnumerateFiles())
            f.CopyTo(Path.Combine(target.FullName, f.Name));
        foreach (var d in source.EnumerateDirectories())
            CopyDirectory(d, new DirectoryInfo(Path.Combine(target.FullName, d.Name)));
    }

    // ----- Device changes since last scan --------------------------------

    /// <summary>Compares with CurrentDevices.json from the last run, then saves the current list.</summary>
    public static (List<string> Added, List<string> Removed) CompareWithLastScan(DirectoryInfo inputDir, IReadOnlyList<Device> devices, bool save = true)
    {
        string path = Path.Combine(inputDir.FullName, SnapshotFile);
        var now = devices.Select(d => d.ToString()).ToList();
        var last = new List<string>();

        if (File.Exists(path))
        {
            try { last = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? new(); }
            catch (JsonException) { /* unreadable - treat as empty */ }
        }

        var added = now.Except(last, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = last.Except(now, StringComparer.OrdinalIgnoreCase).ToList();

        if (save)
            File.WriteAllText(path, JsonSerializer.Serialize(now, new JsonSerializerOptions { WriteIndented = true }));

        return (added, removed);
    }
}

// ---------------------------------------------------------------------------
// Finds the real "Saved Games" folder, even if the user moved it
// ---------------------------------------------------------------------------

static class KnownFolders
{
    static readonly Guid SavedGamesId = new("4C5C32FF-BB9D-43b0-B5B4-2D72E54EAAA4");

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    public static string SavedGames()
    {
        try
        {
            if (SHGetKnownFolderPath(SavedGamesId, 0, IntPtr.Zero, out var p) == 0)
            {
                try { return Marshal.PtrToStringUni(p)!; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
        }
        catch (Exception) { /* fall through */ }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
    }
}
