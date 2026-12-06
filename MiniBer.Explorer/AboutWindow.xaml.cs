/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;

namespace MiniBer.Explorer
{
    /// <summary>
    /// What the program is: its version, the version of the library it uses, where they come from.
    /// </summary>
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            ProgramText.Text = $"MiniBer Explorer {Version(typeof(AboutWindow).Assembly)}";
            LibraryText.Text = $"With the library MiniBer {Version(typeof(Node).Assembly)}";
        }

        // The version of an assembly as it is written in its project, without the commit that follows it.
        private static string Version(Assembly assembly) =>
            (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

        // The address, in the browser of the system.
        private void OnLink(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                // No program opens addresses on this system: the address can still be read.
            }
            e.Handled = true;
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
