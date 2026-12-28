using System.Configuration;
using System.Data;
using System.Windows;

namespace DCSInputSanitizerGUI
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // Colour the title bar of every window (main window, repair, backups, help) when it opens
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => TitleBar.Apply((Window)sender)));

            base.OnStartup(e);
        }
    }
}
