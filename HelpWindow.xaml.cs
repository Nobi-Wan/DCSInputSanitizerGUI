using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;

namespace DCSInputSanitizerGUI;

public partial class HelpWindow : Window
{
    // TODO: put your repository's address here
    const string RepoUrl = "https://github.com/Nobi-Wan/DCSInputSanitizerGUI";

    public HelpWindow()
    {
        InitializeComponent();

        // Version from the project settings (Properties → Package → Package version, or <Version> in the .csproj)
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionRun.Text = v == null ? "" : $"Version {v.Major}.{v.Minor}.{v.Build}";

        RepoLink.NavigateUri = new Uri(RepoUrl);
        RepoRun.Text = RepoUrl.Replace("https://", "");
    }

    void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    // IsCancel only closes dialogs opened with ShowDialog(); this window is opened with Show()
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
