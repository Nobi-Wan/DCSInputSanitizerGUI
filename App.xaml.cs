using System.Windows;
using DcsSanitizer.Core;

namespace DCSInputSanitizerGUI;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Backup folder chosen by the user (null = next to the Input folder)
        Sanitizer.BackupRoot = AppSettings.Load().BackupFolder;

        // Colour the title bar of every window (main window, repair, backups, help) when it opens
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => TitleBar.Apply((Window)sender)));

        base.OnStartup(e);
    }
}
