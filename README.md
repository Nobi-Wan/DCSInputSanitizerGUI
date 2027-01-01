# DCS Input Sanitizer

Get your DCS World controller bindings back after Windows gave your joystick, throttle or pedals a new ID.

<!-- Add a screenshot: save it as docs/screenshot.png in the repository -->
![DCS Input Sanitizer main window](docs/screenshot.png)

## The problem

DCS World stores your bindings per aircraft module, in files named after the controller **and its Windows device ID**:

```
Saved Games\DCS\Config\Input\F-16C_50\joystick\
    Joystick - HOTAS Warthog {CAE96720-C1AE-11e8-8001-444553540000}.diff.lua
```

Windows sometimes gives a controller a new ID, for example after you plug it into another USB port, update drivers or reinstall Windows. DCS then treats it as a brand-new device, and all your bindings for it seem to be gone. They aren't: they are still on disk, under the old ID.

Fixing that by hand means renaming dozens of files across every module. This tool does it for you.

## Features

- **Overview at a glance.** A table of all modules and controllers shows, for every combination, whether the bindings are **OK**, still use an **old ID**, or belong to a controller that is **not plugged in**.
- **One-click repair.** Moves bindings from the old ID to the new one, so DCS finds them again.
  - Preview before anything changes: pick which modules to repair.
  - If DCS has already created a fresh default file for the new ID, you choose which one to keep: your old bindings or DCS's file.
  - Identical controllers (e.g. two of the same pedals) are detected and left for you to sort out, instead of guessing.
- **Clean up old controllers.** Remove bindings of a controller you no longer own, one controller at a time.
- **Automatic backups.** A full copy of the Input folder is made before every change, next to the Input folder or in a folder of your choice.
  - Restore any backup with one click. Your current state is kept as a backup too, so a restore can be undone.
  - Delete old backups or keep only the newest five.
- **Notices new IDs by itself.** Plugging a controller in or out triggers a rescan.
- **Finds your DCS folder.** Works with `Saved Games\DCS` and the older `Saved Games\DCS.openbeta`, even if you moved your Saved Games folder.

## Download and use

1. Download `DCSInputSanitizerGUI.exe` from the [Releases](../../releases) page. Nothing to install; .NET is included.
2. **Plug in all your controllers**, then start the program.
3. If a controller got a new ID, a blue banner tells you. Click **Repair**, check the list, and confirm.
4. Start DCS. Your bindings are back.

**Close DCS before repairing or restoring.** While DCS is running it can write binding files again, for example when you save in the controls menu, and undo the changes.

### Windows SmartScreen warning

The program isn't digitally signed, so Windows may show *"Windows protected your PC"* on first start. Click **More info → Run anyway**. If you'd rather not trust a downloaded .exe, build it yourself from the source (see below).

### What the colours mean

| Status | Meaning |
|---|---|
| **OK** (green) | The file matches a connected controller. Nothing to do. |
| **Old ID** (amber) | The controller is connected, but the file still uses its old ID. Repair moves it to the new ID. |
| **Unplugged** (grey) | No controller with this name is connected right now. Plug it in, or remove its bindings if you no longer use it. |
| **—** | No bindings for this controller in this module. |

## Backups

Before every change, a full copy of the Input folder is made. By default, backups are stored next to your Input folder, e.g.

```
Saved Games\DCS\Config\Input-backup-2026-12-14--19-43-05
```

To keep the DCS Config folder clean, you can choose a folder of your own in the **Backups** window (**Change…**), for example on another drive. There, backups are named after the install, so DCS and DCS.openbeta can share one folder:

```
D:\DCS Backups\DCS-Input-backup-2026-12-14--19-43-05
```

When you change the folder, the app offers to move your existing backups there. **Use default** switches back.

Restoring a backup keeps your current bindings as another backup, so a restore can be undone. With a folder of your own, that copy is moved there too.

Backups are plain folder copies. You can also restore one by hand: close DCS, rename `Input` to something else, and copy the backup folder into `Config` under the name `Input`.

### Settings

The chosen backup folder is saved in `%AppData%\DCSInputSanitizer\settings.json`. Delete that file to go back to the default settings.

## Build from source

Requirements:
- Windows 10 or 11 (x64)
- Visual Studio 2022 with the **.NET desktop development** workload (includes the .NET 9 SDK)

Steps:
1. Clone the repository and open `DCSInputSanitizer.sln`.
2. Set **DCSInputSanitizerGUI** as the startup project and press **F5**.

To build the single self-contained .exe, either use **Publish** in Visual Studio (Folder target, Self-contained, win-x64, Produce single file), or run this in the `DCSInputSanitizerGUI` folder:

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

### Project structure

| Project | Contents |
|---|---|
| `DcsSanitizer.Core` | Scanning, classifying, repairing and backing up the binding files. No UI. |
| `DCSInputSanitizerGUI` | The WPF application (main window, repair dialog, backups dialog). |

Controllers are read with DirectInput via [SharpDX](https://github.com/sharpdx/SharpDX); the UI uses the [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) package.

## Disclaimer

This is a community tool and not affiliated with Eagle Dynamics or DCS World. It only renames, copies and deletes files in your `Config\Input` folder, and always makes a backup first. Use at your own risk.

## License

See [LICENSE](LICENSE).
