/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MiniBer.Explorer
{
    public partial class MainWindow : Window
    {
        private const string Program = "MiniBer Explorer";
        private const string NoType = "No type: the nodes alone";

        // More bytes than these are not written in the window: the structure still covers all of them.
        private const int MostBytesShown = 16 * 1024;

        private readonly ExplorerDocument document = new();
        private string dataName = "";

        // Where the data and the modules were read: what F5 reads again. Null for data that is not from a file.
        private string? dataPath;
        private readonly Dictionary<string, string> modulePaths = new(StringComparer.OrdinalIgnoreCase);

        // The files opened last. What is opened to take a picture of the window, or read again, is not among them.
        private readonly RecentFiles recent = RecentFiles.ForUser();
        private bool remember = true;
        private bool updating;
        private DecodeResult? decoded;
        private string? csharp;
        private string? example;
        private readonly Dictionary<RichTextBox, (string Text, CodeLanguage? Language)> code = [];
        private TreeItem? selected;

        public MainWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Opens what was given on the command line.
        /// </summary>
        public void Start(IReadOnlyList<string> files, string? type, bool sample, int select, string? tab, bool about, string? screenshot)
        {
            foreach (TabItem item in Tabs.Items)
            {
                if (string.Equals(item.Header as string, tab, StringComparison.OrdinalIgnoreCase)) Tabs.SelectedItem = item;
            }
            remember = screenshot == null;
            if (sample)
            {
                LoadSample();
            }
            else
            {
                try
                {
                    foreach (string file in files) Open(file, IsModule(file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warn(ex.Message);
                }
                Refresh(type);
            }
            if (select >= 0 && decoded != null && ExplorerDocument.Find(decoded.Roots, select) is TreeItem found)
            {
                SelectRow(found);
            }
            if (screenshot != null)
            {
                Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    if (!about)
                    {
                        SavePicture(this, screenshot);
                        Application.Current.Shutdown();
                        return;
                    }
                    // The picture is of the About window, once it is there.
                    var window = new AboutWindow { Owner = this };
                    window.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                    {
                        SavePicture(window, screenshot);
                        Application.Current.Shutdown();
                    });
                    window.Show();
                });
            }
            else if (about)
            {
                Loaded += (_, _) => OnAbout(this, new RoutedEventArgs());
            }
        }

        private void Warn(string text) => MessageBox.Show(this, text, Program, MessageBoxButton.OK, MessageBoxImage.Warning);

        // ---------------------------------------------------------------
        // Opening data and modules.
        // ---------------------------------------------------------------

        private static bool IsModule(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".asn" or ".asn1";

        private void Open(string path, bool module)
        {
            path = Path.GetFullPath(path);
            string name = Path.GetFileName(path);
            if (module)
            {
                document.AddModule(name, File.ReadAllText(path));
                modulePaths[name] = path;
            }
            else
            {
                document.SetData(InputReader.FromFile(File.ReadAllBytes(path), out string format), format);
                dataName = name;
                dataPath = path;
            }
            if (remember) recent.Add(path, module);
        }

        private void OpenAll(IEnumerable<string> paths, bool? modules = null)
        {
            try
            {
                foreach (string path in paths) Open(path, modules ?? IsModule(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn(ex.Message);
            }
            Refresh(TypeBox.SelectedItem as string);
        }

        private void LoadSample()
        {
            document.ClearModules();
            modulePaths.Clear();
            document.AddModule(Sample.ModuleName, Sample.Module);
            InputReader.TryFromText(Sample.Hex, out byte[] bytes, out _);
            document.SetData(bytes, "sample");
            dataName = "Sample";
            dataPath = null;
            Refresh(Sample.TypeName);
        }

        private void OnOpenFile(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "Open encoded data", Filter = "All files|*.*" };
            if (dialog.ShowDialog(this) == true) OpenAll([dialog.FileName]);
        }

        private void OnAddModules(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Add ASN.1 modules",
                Filter = "ASN.1 modules|*.asn;*.asn1|All files|*.*",
                Multiselect = true,
            };
            if (dialog.ShowDialog(this) == true) OpenAll(dialog.FileNames, modules: true);
        }

        private void OnClearModules(object sender, RoutedEventArgs e)
        {
            document.ClearModules();
            modulePaths.Clear();
            Refresh(null);
        }

        /// <summary>
        /// Reads the data and the modules again from their files, and shows the value that was shown.
        /// </summary>
        private void OnReload(object sender, RoutedEventArgs e)
        {
            if (dataPath == null && modulePaths.Count == 0) return;
            int offset = selected?.Offset ?? -1;
            bool remembered = remember;
            remember = false;
            try
            {
                foreach (string path in modulePaths.Values.ToList()) Open(path, module: true);
                if (dataPath != null) Open(dataPath, module: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn(ex.Message);
            }
            finally
            {
                remember = remembered;
            }
            Refresh(TypeBox.SelectedItem as string);
            if (offset >= 0 && decoded != null && ExplorerDocument.Find(decoded.Roots, offset) is TreeItem found) SelectRow(found);
            StatusData.Text += $"   read again at {DateTime.Now:HH:mm:ss}";
        }

        // The menu of the files opened last, written when the File menu opens.
        private void OnFileOpened(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, sender)) return;
            ReloadItem.IsEnabled = dataPath != null || modulePaths.Count > 0;
            RecentItem.Items.Clear();
            RecentItem.IsEnabled = recent.Files.Count > 0;
            foreach (var file in recent.Files)
            {
                // An underscore in a menu marks the key of the item: two of them are one that is shown.
                var item = new MenuItem { Header = ((file.Module ? "Modules: " : "") + file.Path).Replace("_", "__"), Tag = file };
                item.Click += OnRecent;
                RecentItem.Items.Add(item);
            }
            if (recent.Files.Count > 0)
            {
                RecentItem.Items.Add(new Separator());
                var clear = new MenuItem { Header = "_Clear the list" };
                clear.Click += (_, _) => recent.Clear();
                RecentItem.Items.Add(clear);
            }
        }

        private void OnRecent(object sender, RoutedEventArgs e)
        {
            var file = (RecentFile)((MenuItem)sender).Tag;
            if (!File.Exists(file.Path))
            {
                recent.Remove(file.Path);
                Warn($"The file is not there any more: {file.Path}");
                return;
            }
            OpenAll([file.Path], file.Module);
        }

        private void OnSample(object sender, RoutedEventArgs e) => LoadSample();

        private void OnPaste(object sender, RoutedEventArgs e)
        {
            if (Clipboard.ContainsFileDropList())
            {
                OpenAll(Clipboard.GetFileDropList().Cast<string>());
                return;
            }
            string text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
            if (!InputReader.TryFromText(text, out byte[] bytes, out string format))
            {
                MessageBox.Show(this, "The clipboard holds no hexadecimal, Base64 or PEM text.", Program,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            document.SetData(bytes, format);
            dataName = "Pasted";
            dataPath = null;
            Refresh(TypeBox.SelectedItem as string);
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) OpenAll(paths);
        }

        private void OnExit(object sender, RoutedEventArgs e) => Close();

        // ---------------------------------------------------------------
        // Showing what is decoded.
        // ---------------------------------------------------------------

        private void OnChoiceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!updating && IsInitialized) ShowDecoded();
        }

        /// <summary>
        /// After the data or the modules change: the list of the types, then what is decoded.
        /// </summary>
        private void Refresh(string? type)
        {
            updating = true;
            var names = new List<string> { NoType };
            names.AddRange(document.TypeNames);
            TypeBox.ItemsSource = names;
            // The type that was chosen, if it is still there; without one, a type the data is a value of.
            TypeBox.SelectedItem = type != null && type != NoType && names.Contains(type) ? type : document.MatchingType() ?? NoType;
            updating = false;

            bool empty = document.Data.Length == 0;
            Title = empty ? Program : $"{dataName} - {Program}";
            StatusData.Text = empty
                ? "No data"
                : $"{dataName}   {document.Data.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes   {document.Format}";
            ModulesText.Text = document.ModuleNames.Count == 0
                ? "No modules: Ctrl+M adds them"
                : "Modules: " + string.Join(", ", document.ModuleNames);
            RemoveModulesItem.IsEnabled = document.ModuleNames.Count > 0;
            EmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ShowDecoded();
        }

        private void ShowDecoded()
        {
            string? type = TypeBox.SelectedItem as string;
            var rules = RulesBox.SelectedIndex switch
            {
                1 => EncodingRules.Der,
                2 => EncodingRules.Cer,
                _ => EncodingRules.Ber,
            };
            decoded = document.Decode(type == NoType ? null : type, rules);
            bool empty = document.Data.Length == 0;

            selected = null;
            Tree.ItemsSource = decoded.Roots;
            ChecksList.ItemsSource = empty ? null : decoded.Checks;
            string needsType = type == null || type == NoType
                ? "Choose a type to see the value written this way."
                : $"The data is not a value of {type}: the checks say why. Choose another type to see the value written this way.";
            SetCode(JsonText, decoded.Json ?? needsType, decoded.Json == null ? null : CodeLanguage.Json);
            SetCode(XmlText, decoded.Xml ?? needsType, decoded.Xml == null ? null : CodeLanguage.Xml);
            SaveJsonItem.IsEnabled = decoded.Json != null;
            SaveXmlItem.IsEnabled = decoded.Xml != null;
            csharp = document.CSharp(type == NoType ? null : type);
            SetCode(CSharpText, csharp ?? "Add ASN.1 modules to see the C# classes that MiniBer.Generator writes for them.",
                csharp == null ? null : CodeLanguage.CSharp);
            SaveCSharpItem.IsEnabled = csharp != null;
            example = type == null || type == NoType || empty
                ? null
                : document.Example(type, dataPath == null ? null : Path.GetFileName(dataPath), rules, LibraryVersion);
            SetCode(ExampleText, example ?? "Open data, add ASN.1 modules and choose a type to see a C# program that reads the data with the classes of the C# tab.",
                example == null ? null : CodeLanguage.CSharp);
            SaveExampleItem.IsEnabled = example != null;
            BytesTitle.Text = document.Data.Length > MostBytesShown
                ? $"BYTES (THE FIRST {MostBytesShown} OF {document.Data.Length})"
                : "BYTES";

            int failed = decoded.Checks.Count(c => !c.Passed);
            StatusChecks.Text = empty ? "" : failed == 0 ? "All checks passed" : failed == 1 ? "1 check failed" : $"{failed} checks failed";
            StatusChecks.Foreground = (Brush)FindResource(failed == 0 ? "PassedBrush" : "FailedBrush");

            if (decoded.Roots.FirstOrDefault() is TreeItem root) SelectRow(root);
            else Select(null);
        }

        // A text is written in its box when the box is seen: the tabs that are not open cost nothing.
        private void SetCode(RichTextBox box, string text, CodeLanguage? language)
        {
            code[box] = (text, language);
            if (box.IsVisible) WriteCode(box);
        }

        private void OnCodeVisible(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is RichTextBox { IsVisible: true } box) WriteCode(box);
        }

        private void WriteCode(RichTextBox box)
        {
            if (code.Remove(box, out var waiting)) CodeDocument.Show(box, waiting.Text, waiting.Language);
        }

        private void OnSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is TreeItem item) Select(item);
        }

        // Selects the row of a value, opening the rows it is in.
        private void SelectRow(TreeItem item)
        {
            if (decoded != null)
            {
                foreach (var parent in ExplorerDocument.PathTo(decoded.Roots, item)) parent.IsExpanded = true;
            }
            if (selected != null && selected != item) selected.IsSelected = false;
            item.IsSelected = true;
            Select(item);
        }

        private void Select(TreeItem? item)
        {
            selected = item;
            DetailsList.ItemsSource = item?.Details;
            StatusSelection.Text = item == null || item.Offset < 0
                ? ""
                : $"Offset {item.Offset} (0x{item.Offset:X})   header {item.HeaderLength}   contents {item.Length}";
            ShowBytes(item);
        }

        /// <summary>
        /// The bytes as a hex editor shows them, with those of the selected value marked: header, then contents.
        /// </summary>
        private void ShowBytes(TreeItem? item)
        {
            byte[] data = document.Data;
            int shown = Math.Min(data.Length, MostBytesShown);
            int headerStart = shown, contentsStart = shown, end = shown;
            if (item != null && item.Offset >= 0 && item.Offset < shown)
            {
                headerStart = item.Offset;
                contentsStart = Math.Min(shown, headerStart + item.HeaderLength);
                end = Math.Min(shown, contentsStart + item.Length);
            }
            BytesView.Show(data, shown, headerStart, contentsStart, end);
        }

        // A click on a byte: the innermost value that byte belongs to.
        private void OnByteClicked(object? sender, int index)
        {
            if (decoded != null && ExplorerDocument.FindAt(decoded.Roots, index) is TreeItem item) SelectRow(item);
        }

        private void SetExpanded(bool expanded)
        {
            if (decoded == null) return;
            foreach (var item in ExplorerDocument.All(decoded.Roots)) item.IsExpanded = expanded;
        }

        private void OnExpandAll(object sender, RoutedEventArgs e) => SetExpanded(true);

        // The narrowest and the widest a column of the structure is dragged to.
        private const double NarrowestColumn = 90, WidestColumn = 900;

        private void OnTreeHeaderSized(object sender, SizeChangedEventArgs e) => PlaceColumns();

        private void OnColumnDragged(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
        {
            var column = TreeHeader.ColumnDefinitions[int.Parse((string)((FrameworkElement)sender).Tag, CultureInfo.InvariantCulture)];
            column.Width = new GridLength(Math.Clamp(column.Width.Value + e.HorizontalChange, NarrowestColumn, WidestColumn));
            PlaceColumns();
        }

        // Tells the rows of the structure where the columns under the titles are. The values end
        // before the place of the bar that scrolls the rows.
        private void PlaceColumns()
        {
            var widths = TreeHeader.ColumnDefinitions;
            TreeRow.SetColumns(Tree, new TreeColumns(widths[0].Width.Value, widths[1].Width.Value, widths[2].Width.Value, widths[3].Width.Value,
                Math.Max(0, TreeHeader.ActualWidth - SystemParameters.VerticalScrollBarWidth - 8)));
        }

        private void OnCollapseAll(object sender, RoutedEventArgs e)
        {
            SetExpanded(false);
            // The rows that are left: the outermost ones.
            if (decoded?.Roots.FirstOrDefault() is TreeItem root) SelectRow(root);
        }

        // ---------------------------------------------------------------
        // Copying and saving.
        // ---------------------------------------------------------------

        private string? SelectedHex(bool withHeader)
        {
            if (selected == null || selected.Offset < 0) return null;
            int from = selected.Offset + (withHeader ? 0 : selected.HeaderLength);
            int to = Math.Min(document.Data.Length, selected.Offset + selected.HeaderLength + selected.Length);
            return to <= from ? null : ExplorerDocument.Hex(document.Data, from, to - from, int.MaxValue);
        }

        private string? SelectedValue()
        {
            if (selected == null) return null;
            foreach (var detail in selected.Details)
            {
                if (detail.Key == "Value") return detail.Value;
            }
            return selected.ValueText.Length > 0 ? selected.ValueText : null;
        }

        private static void Copy(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Another program holds the clipboard: nothing is copied this time.
            }
        }

        private void OnEditOpened(object sender, RoutedEventArgs e)
        {
            CopyValueItem.IsEnabled = SelectedValue() != null;
            CopyBytesItem.IsEnabled = SelectedHex(true) != null;
            CopyContentsItem.IsEnabled = SelectedHex(false) != null;
            SetContentsItem(ContentsItem, "Read contents as _nodes", "Show contents as _bytes");
        }

        private void OnTreeMenuOpened(object sender, RoutedEventArgs e) =>
            SetContentsItem(ContentsMenuItem, "Read contents as nodes", "Show contents as bytes");

        // The same item reads the contents of the selected value as nodes, and takes them away.
        private void SetContentsItem(MenuItem item, string read, string close)
        {
            item.Header = selected?.ContentsRead == true ? close : read;
            item.IsEnabled = selected != null && (selected.ContentsRead || selected.CanReadContents);
        }

        // Nothing is read this way unless asked: bytes that are not an encoding can look like one.
        private void OnContents(object sender, RoutedEventArgs e)
        {
            if (selected == null || decoded == null) return;
            int offset = selected.Offset;
            if (selected.ContentsRead)
            {
                document.CloseContents(selected);
            }
            else if (!selected.CanReadContents)
            {
                return;
            }
            else if (!document.ReadContents(selected))
            {
                Warn("The contents of this value are not encoded nodes.");
                return;
            }
            ShowDecoded();
            var rows = ExplorerDocument.All(decoded.Roots).Where(r => r.Offset == offset).ToList();
            if ((rows.Find(r => r.ContentsRead || r.CanReadContents) ?? rows.FirstOrDefault()) is TreeItem row) SelectRow(row);
        }

        private void OnCopyValue(object sender, RoutedEventArgs e) => Copy(SelectedValue());

        private void OnCopyBytes(object sender, RoutedEventArgs e) => Copy(SelectedHex(true));

        private void OnCopyContents(object sender, RoutedEventArgs e) => Copy(SelectedHex(false));

        private void Save(string? text, string extension, string filter)
        {
            if (text == null) return;
            var dialog = new SaveFileDialog
            {
                FileName = Path.GetFileNameWithoutExtension(dataName) + extension,
                Filter = filter + "|All files|*.*",
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dialog.FileName, text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn(ex.Message);
            }
        }

        private void OnSaveJson(object sender, RoutedEventArgs e) => Save(decoded?.Json, ".json", "JSON|*.json");

        private void OnSaveXml(object sender, RoutedEventArgs e) => Save(decoded?.Xml, ".xml", "XML|*.xml");

        private void OnSaveCSharp(object sender, RoutedEventArgs e) => Save(csharp, ".cs", "C#|*.cs");

        private void OnSaveExample(object sender, RoutedEventArgs e) => Save(example, ".Example.cs", "C#|*.cs");

        // The version of the library, as it is written in its project, without the commit that follows it.
        private static string LibraryVersion =>
            (typeof(Node).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

        // ---------------------------------------------------------------
        // Keys, theme, about.
        // ---------------------------------------------------------------

        // The keys the menus name. A text box that copies its own selection has already taken Ctrl+C.
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.Control && e.Key == Key.O) OnOpenFile(sender, e);
            else if (modifiers == ModifierKeys.Control && e.Key == Key.V) OnPaste(sender, e);
            else if (modifiers == ModifierKeys.Control && e.Key == Key.M) OnAddModules(sender, e);
            else if (modifiers == ModifierKeys.None && e.Key == Key.F5) OnReload(sender, e);
            else if (modifiers == ModifierKeys.Control && e.Key == Key.C) OnCopyValue(sender, e);
            else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C) OnCopyBytes(sender, e);
            else if (modifiers == ModifierKeys.Control && e.Key == Key.R) OnContents(sender, e);
            else return;
            e.Handled = true;
        }

        private void OnTheme(object sender, RoutedEventArgs e)
        {
            string name = (string)((MenuItem)sender).Tag;
            ((App)Application.Current).SetTheme(name);
            ThemeSystemItem.IsChecked = name == "system";
            ThemeLightItem.IsChecked = name == "light";
            ThemeDarkItem.IsChecked = name == "dark";
        }

        private void OnAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

        // ---------------------------------------------------------------
        // The window as a picture.
        // ---------------------------------------------------------------

        private static void SavePicture(Window window, string path)
        {
            var content = (FrameworkElement)window.Content;
            int width = (int)Math.Ceiling(content.ActualWidth), height = (int)Math.Ceiling(content.ActualHeight);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None }, null, new Rect(0, 0, width, height));
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }
}
