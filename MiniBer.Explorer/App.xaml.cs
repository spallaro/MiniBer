/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Windows;

namespace MiniBer.Explorer
{
    /// <summary>
    /// MiniBer.Explorer [files] [--type Module.Type] [--sample] [--select offset] [--tab name] [--about] [--theme light|dark] [--screenshot picture.png]
    /// </summary>
    /// <remarks>
    /// Files with the .asn or .asn1 extension are opened as modules, the first of the others as data.
    /// --sample opens the sample: a small module and a value of it.
    /// --select shows the value that starts at that offset of the data, as if its row were chosen.
    /// --tab shows one of the tabs: Structure, JSON, XML, C#.
    /// --about opens the About window.
    /// With --screenshot the window is saved as a picture and the program ends: a check that it shows
    /// what is expected, without anyone looking at the screen.
    /// </remarks>
    public partial class App : Application
    {
        private void OnStartup(object sender, StartupEventArgs e)
        {
            var files = new List<string>();
            string? type = null;
            string? screenshot = null;
            int select = -1;
            bool sample = false;
            string? tab = null;
            bool about = false;
            for (int i = 0; i < e.Args.Length; i++)
            {
                if (e.Args[i] == "--type" && i + 1 < e.Args.Length) type = e.Args[++i];
                else if (e.Args[i] == "--screenshot" && i + 1 < e.Args.Length) screenshot = e.Args[++i];
                else if (e.Args[i] == "--sample") sample = true;
                else if (e.Args[i] == "--about") about = true;
                else if (e.Args[i] == "--tab" && i + 1 < e.Args.Length) tab = e.Args[++i];
                else if (e.Args[i] == "--theme" && i + 1 < e.Args.Length) SetTheme(e.Args[++i]);
                else if (e.Args[i] == "--select" && i + 1 < e.Args.Length && int.TryParse(e.Args[++i], out int offset)) select = offset;
                else files.Add(e.Args[i]);
            }
            var window = new MainWindow();
            window.Start(files, type, sample, select, tab, about, screenshot);
            window.Show();
        }

        /// <summary>Light or dark, whatever the system says; any other name follows the system.</summary>
        public void SetTheme(string name)
        {
#pragma warning disable WPF0001 // ThemeMode is marked as experimental.
            ThemeMode = string.Equals(name, "dark", StringComparison.OrdinalIgnoreCase) ? ThemeMode.Dark
                : string.Equals(name, "light", StringComparison.OrdinalIgnoreCase) ? ThemeMode.Light
                : ThemeMode.System;
#pragma warning restore WPF0001
        }
    }
}
