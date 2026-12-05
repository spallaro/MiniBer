/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MiniBer.Explorer
{
    public partial class MainWindow : Window
    {
        private const string NoType = "No type: the nodes alone";

        // More bytes than these are not written in the window: the structure still covers all of them.
        private const int MostBytesShown = 16 * 1024;

        private readonly ExplorerDocument document = new();
        private string dataName = "";
        private bool updating;

        public MainWindow()
        {
            InitializeComponent();
            string? library = typeof(Node).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (library != null)
            {
                Title = $"MiniBer Explorer - MiniBer {library.Split('+')[0]}";
            }
        }

        /// <summary>
        /// Opens what was given on the command line, or the sample if nothing was.
        /// </summary>
        public void Start(IReadOnlyList<string> files, string? type, string? screenshot)
        {
            try
            {
                foreach (string file in files) Open(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "MiniBer Explorer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            if (files.Count == 0)
            {
                LoadSample();
            }
            else
            {
                Refresh(type);
            }
            if (screenshot != null)
            {
                Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    SavePicture(screenshot);
                    Application.Current.Shutdown();
                });
            }
        }

        // ---------------------------------------------------------------
        // Opening data and modules.
        // ---------------------------------------------------------------

        private static bool IsModule(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".asn" or ".asn1";

        private void Open(string path)
        {
            if (IsModule(path))
            {
                document.AddModule(Path.GetFileName(path), File.ReadAllText(path));
            }
            else
            {
                document.SetData(InputReader.FromFile(File.ReadAllBytes(path), out string format), format);
                dataName = Path.GetFileName(path);
            }
        }

        private void OpenAll(IEnumerable<string> paths)
        {
            try
            {
                foreach (string path in paths) Open(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "MiniBer Explorer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Refresh(TypeBox.SelectedItem as string);
        }

        private void LoadSample()
        {
            document.ClearModules();
            document.AddModule(Sample.ModuleName, Sample.Module);
            InputReader.TryFromText(Sample.Hex, out byte[] bytes, out _);
            document.SetData(bytes, "sample");
            dataName = "Sample";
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
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                foreach (string path in dialog.FileNames)
                {
                    document.AddModule(Path.GetFileName(path), File.ReadAllText(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "MiniBer Explorer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Refresh(TypeBox.SelectedItem as string);
        }

        private void OnClearModules(object sender, RoutedEventArgs e)
        {
            document.ClearModules();
            Refresh(null);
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
                MessageBox.Show(this, "The clipboard holds no hexadecimal, Base64 or PEM text.", "MiniBer Explorer",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            document.SetData(bytes, format);
            dataName = "Pasted";
            Refresh(TypeBox.SelectedItem as string);
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) OpenAll(paths);
        }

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
            TypeBox.SelectedItem = type != null && names.Contains(type) ? type : NoType;
            updating = false;

            DataText.Text = document.Data.Length == 0
                ? "No data: open a file, paste, or drop a file here"
                : $"{dataName}: {document.Data.Length} bytes, {document.Format}";
            ModulesText.Text = document.ModuleNames.Count == 0
                ? "No modules"
                : "Modules: " + string.Join(", ", document.ModuleNames);
            ShowDecoded();
        }

        private void ShowDecoded()
        {
            string? type = TypeBox.SelectedItem as string;
            var rules = RulesBox.SelectedIndex switch
            {
                1 => EncodingRules.Ber,
                2 => EncodingRules.Cer,
                _ => EncodingRules.Der,
            };
            var result = document.Decode(type == NoType ? null : type, rules);

            Tree.ItemsSource = result.Roots;
            ChecksList.ItemsSource = result.Checks;
            const string needsType = "Choose a type to see the value written this way.";
            JsonText.Text = result.Json ?? needsType;
            XmlText.Text = result.Xml ?? needsType;
            BytesTitle.Text = document.Data.Length > MostBytesShown
                ? $"Bytes (the first {MostBytesShown} of {document.Data.Length})"
                : $"Bytes ({document.Data.Length})";
            Select(result.Roots.FirstOrDefault());
        }

        private void OnSelected(object sender, RoutedPropertyChangedEventArgs<object> e) => Select(e.NewValue as TreeItem);

        private void Select(TreeItem? item)
        {
            DetailsList.ItemsSource = item?.Details;
            ShowBytes(item);
        }

        /// <summary>
        /// The bytes in hexadecimal, with those of the selected value marked: header, then contents.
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
            BytesText.Inlines.Clear();
            AddBytes(data, 0, headerStart, null);
            AddBytes(data, headerStart, contentsStart, (Brush)FindResource("HeaderBrush"));
            AddBytes(data, contentsStart, end, (Brush)FindResource("ContentsBrush"));
            AddBytes(data, end, shown, null);
        }

        private void AddBytes(byte[] data, int from, int to, Brush? background)
        {
            if (to <= from) return;
            var run = new Run(BitConverter.ToString(data, from, to - from).Replace('-', ' ') + " ");
            if (background != null) run.Background = background;
            BytesText.Inlines.Add(run);
        }

        // ---------------------------------------------------------------
        // The window as a picture.
        // ---------------------------------------------------------------

        private void SavePicture(string path)
        {
            var content = (FrameworkElement)Content;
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
