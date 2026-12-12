using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Shell;
using System.Windows.Input;
using System.Windows.Threading;

namespace DevFolderCleaner
{
    internal sealed class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            var app = new Application();
            var view = new Program(args.FirstOrDefault());
            app.Run(view.window);
        }

        readonly Window window;
        readonly TextBox location, search;
        readonly ItemsControl rows;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        ScanResult results = new ScanResult();
        CancellationTokenSource cancellation;
        bool scanned;
        volatile string currentPath;
        bool busy, recycling;

        T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        Button ButtonNamed(string name) { return Find<Button>(name); }
        void Label(string name, string text) { Find<TextBlock>(name).Text = text; }
        void SetStatus(string text)
        {
            Label("Status", text);
            Find<DockPanel>("Footer").Visibility = String.IsNullOrEmpty(text) && results.Warnings.Count == 0
                ? Visibility.Collapsed : Visibility.Visible;
        }

        void ConfigureTitleBar()
        {
            WindowChrome.SetWindowChrome(window, new WindowChrome {
                CaptionHeight = 55, ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(14)
            });
            WindowChrome.SetIsHitTestVisibleInChrome(Find<StackPanel>("Caption"), true);
            ButtonNamed("Close").Click += delegate { window.Close(); };
            ButtonNamed("Minimize").Click += delegate { window.WindowState = WindowState.Minimized; };
            ButtonNamed("Maximize").Click += delegate {
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            var icon = Find<System.Windows.Shapes.Path>("MaximizeIcon");
            var normal = icon.Data;
            window.StateChanged += delegate {
                bool full = window.WindowState == WindowState.Maximized;
                Find<Grid>("Frame").Margin = new Thickness(full ? 7 : 0);
                icon.Data = full ? System.Windows.Media.Geometry.Parse("M9,8 V5 H19 V15 H16 M5,9 H15 V19 H5 Z") : normal;
                ButtonNamed("Maximize").ToolTip = full ? "Restore" : "Maximize";
            };
        }

        readonly List<string> folders = new List<string>();
        static readonly string Settings = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "DevFolderCleaner", "folders.txt");

        static IEnumerable<string> Discover()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var found = new List<string>();
            foreach (var parent in new[] { profile, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(profile,"Downloads") })
            {
                if (String.IsNullOrEmpty(parent)) continue;
                try {
                    Scanner.ValidateRoot(parent);
                    foreach (var child in Directory.EnumerateDirectories(parent)) {
                        var dir = new DirectoryInfo(child);
                        if ((dir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        string name = dir.Name.ToLowerInvariant();
                        if (name == "projects" || name == "github" || name == "code" || name == "dev" ||
                            name == "projecten" || name.StartsWith("projects ") ||
                            File.Exists(Path.Combine(child, "package.json"))) found.Add(child);
                    }
                } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
            foreach (var path in new[] { Path.Combine(profile, @"source\repos"), @"C:\Projects", @"C:\Dev" })
                if (Directory.Exists(path)) found.Add(path);
            return found;
        }

        void RenderFolders()
        {
            var panel = Find<WrapPanel>("Folders");
            panel.Children.Clear();
            Find<ScrollViewer>("FolderList").Visibility = folders.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var path in folders) {
                var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4,3,8,3), ToolTip = path };
                var name = new DirectoryInfo(path).Name;
                var text = new TextBlock { Text = name, MaxWidth = 210, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,6,0) };
                if (folders.Count(p => String.Equals(new DirectoryInfo(p).Name, name, StringComparison.OrdinalIgnoreCase)) > 1)
                    text.Text = path;
                var remove = new Button { Content = "×", Padding = new Thickness(9,2,9,3),
                    ToolTip = "Remove from list only\n" + path };
                remove.Click += async delegate {
                    if (busy) return;
                    folders.Remove(path);
                    await SaveAndScan();
                };
                chip.Children.Add(text);
                chip.Children.Add(remove);
                panel.Children.Add(chip);
            }
            ButtonNamed("Scan").IsEnabled = folders.Count != 0 || busy;
        }

        async Task SaveAndScan()
        {
            bool saved = true;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(Settings));
                File.WriteAllLines(Settings, folders);
            } catch (IOException) { saved = false; } catch (UnauthorizedAccessException) { saved = false; }
            RenderFolders();
            await StartScan();
            if (!saved) SetStatus("Could not save your folder list.");
        }

        async Task AddFolders(IEnumerable<string> paths)
        {
            if (busy) return;
            var skipped = new List<string>();
            foreach (string input in paths) {
                try {
                    if (String.IsNullOrWhiteSpace(input)) continue;
                    string path = Scanner.Normalize(input.Trim().Trim('"'));
                    if (File.Exists(path)) path = Path.GetDirectoryName(path);
                    if (String.Equals(Path.GetFileName(path), "node_modules", StringComparison.OrdinalIgnoreCase))
                        path = Path.GetDirectoryName(path);
                    Scanner.ValidateRoot(path);
                    if (!folders.Contains(path, StringComparer.OrdinalIgnoreCase)) folders.Add(path);
                } catch (Exception ex) { skipped.Add(input + " — " + ex.Message); }
            }
            location.Clear();
            await SaveAndScan();
            if (skipped.Count > 0) {
                results.Warnings.AddRange(skipped);
                UpdateStats();
                SetStatus("Skipped " + skipped.Count + " folder(s). See scan notes.");
            } else if (folders.Count == 0) SetStatus("No projects found. Add a folder.");
        }

        void ConfigureLocations(string initial)
        {
            location.TextChanged += delegate {
                Find<TextBlock>("PathHint").Visibility = location.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            };
            window.Loaded += async delegate {
                try {
                    bool first = !File.Exists(Settings);
                    var file = first ? Path.Combine(Path.GetDirectoryName(Settings), "workspace.txt") : Settings;
                    if (File.Exists(file)) {
                        foreach (var line in File.ReadAllLines(file))
                            if (!String.IsNullOrWhiteSpace(line) && Path.IsPathRooted(line) && !folders.Contains(line, StringComparer.OrdinalIgnoreCase))
                                folders.Add(Scanner.Normalize(line));
                    }
                    var paths = first ? Discover().ToList() : new List<string>();
                    if (initial != null) paths.Add(initial);
                    await AddFolders(paths);
                } catch (Exception ex) { RenderFolders(); SetStatus(ex.Message); }
            };
            ButtonNamed("Places").Click += async delegate { await AddFolders(Discover()); };
            location.KeyDown += async (sender, e) => {
                if (e.Key == Key.Enter && !busy && !String.IsNullOrWhiteSpace(location.Text)) {
                    e.Handled = true;
                    await AddFolders(new[] { location.Text });
                }
            };
            window.PreviewDragOver += (sender, e) => {
                e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            window.PreviewDrop += async (sender, e) => {
                e.Handled = true;
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (!busy && paths != null) await AddFolders(paths);
            };
            RenderFolders();
        }

        public Program(string initial)
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            window.Height = Math.Min(window.Height, SystemParameters.WorkArea.Height);
            location = Find<TextBox>("Location");
            search = Find<TextBox>("Filter");
            rows = Find<ItemsControl>("Rows");
            ConfigureTitleBar();
            ConfigureLocations(initial);
            search.TextChanged += delegate { RefreshRows(); };
            ButtonNamed("Browse").Click += async delegate {
                if (!String.IsNullOrWhiteSpace(location.Text)) { await AddFolders(new[] { location.Text }); return; }
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog {
                    Description = "Choose your projects folder", SelectedPath = folders.LastOrDefault() ?? "", ShowNewFolderButton = false })
                    if (dialog.ShowDialog(new Owner(window)) == System.Windows.Forms.DialogResult.OK)
                        await AddFolders(new[] { dialog.SelectedPath });
            };
            ButtonNamed("Scan").Click += async delegate {
                if (cancellation != null) cancellation.Cancel();
                else if (!busy) await StartScan();
            };
            ButtonNamed("Clean").Click += async delegate { await RecycleSelected(); };
            ButtonNamed("SelectAll").Click += delegate {
                foreach (Candidate item in rows.Items) item.Selected = item.CanRecycle;
                RefreshRows();
            };
            ButtonNamed("Clear").Click += delegate {
                foreach (var item in results.Items) item.Selected = false;
                RefreshRows();
            };
            ButtonNamed("Notes").Click += delegate {
                var notes = new Window { Owner = window, Title = "Scan notes", Width = 690, Height = 410,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = new TextBox { IsReadOnly = true, Padding = new Thickness(18), TextWrapping = TextWrapping.Wrap,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = String.Join("\r\n\r\n", results.Warnings) } };
                notes.ShowDialog();
            };
            rows.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowClick));
            timer.Tick += delegate { SetStatus("Scanning  " + currentPath); };
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (!busy) return;
                e.Cancel = true;
                if (cancellation != null) cancellation.Cancel();
                SetStatus("Wait for the current operation to finish before closing.");
            };
            RefreshRows();
            SetStatus("");
        }

        sealed class Owner : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public Owner(Window parent) { Handle = new WindowInteropHelper(parent).Handle; }
        }

        void OnRowClick(object sender, RoutedEventArgs e)
        {
            var source = e.OriginalSource as FrameworkElement;
            var item = source == null ? null : source.Tag as Candidate;
            if (item == null || busy) return;
            var check = source as CheckBox;
            if (check != null) {
                item.Selected = item.CanRecycle && check.IsChecked == true;
                UpdateStats();
            } else {
                try { Process.Start("explorer.exe", "/select,\"" + item.Path + "\""); }
                catch (Exception ex) { SetStatus(ex.Message); }
            }
        }

        void RefreshRows()
        {
            var visible = results.Items.Where(x => x.Path.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            rows.ItemsSource = visible;
            Find<TextBlock>("Hint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            Find<StackPanel>("Empty").Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool filtered = results.Items.Count > 0;
            Label("EmptyTitle", busy && !recycling ? "Scanning workspace…" : filtered ? "No matching projects" :
                !scanned ? (folders.Count == 0 ? "Drop a project folder" : "Ready to scan") : "No dependency folders found");
            
            UpdateStats();
        }

        void UpdateStats()
        {
            var selected = results.Items.Where(x => x.Selected).ToArray();
            int hidden = selected.Count(x => !rows.Items.Contains(x));
            Label("Total", Scanner.Size(results.Items.Sum(x => x.Bytes)));
            Label("Count", results.Items.Count.ToString());
            Label("Selected", Scanner.Size(selected.Sum(x => x.Bytes)));
            Label("Selection", selected.Length + (selected.Length == 1 ? " folder selected" : " folders selected") +
                (hidden > 0 ? "  (" + hidden + " hidden by filter)" : ""));
            Label("CleanLabel", recycling ? "Recycling…" : "Move to Recycle Bin");
            ButtonNamed("Clean").IsEnabled = !busy && selected.Length > 0;
            ButtonNamed("Clear").IsEnabled = !busy && selected.Length > 0;
            ButtonNamed("SelectAll").IsEnabled = !busy && rows.Items.Cast<Candidate>().Any(x => x.CanRecycle);
            ButtonNamed("Notes").Visibility = results.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetBusy(bool value)
        {
            busy = value;
            Find<WrapPanel>("Folders").IsEnabled = location.IsEnabled = search.IsEnabled = rows.IsEnabled = ButtonNamed("Places").IsEnabled = ButtonNamed("Browse").IsEnabled = !busy;
            ButtonNamed("Scan").IsEnabled = !recycling && (busy || folders.Count > 0);
            Label("ScanLabel", busy && !recycling ? "Cancel scan" : "Scan all");
            RefreshRows();
        }

        async Task StartScan()
        {
            if (busy) return;
            var roots = folders.ToArray();
            scanned = false;
            results = new ScanResult();
            search.Clear();
            SetStatus("");
            if (roots.Length == 0) { SetBusy(false); return; }
            cancellation = new CancellationTokenSource();
            SetBusy(true);
            currentPath = roots[0];
            timer.Start();
            try {
                results = await Task.Run(() => Scanner.ScanFolders(roots, cancellation.Token, path => currentPath = path));
                scanned = true;
                SetStatus("");
            } catch (OperationCanceledException) { SetStatus("Scan cancelled."); }
            catch (Exception ex) { SetStatus("Scan failed: " + ex.Message); }
            finally {
                timer.Stop();
                cancellation.Dispose();
                cancellation = null;
                SetBusy(false);
            }
        }
        private async Task RecycleSelected()
        {
            var selected = results.Items.Where(x => x.Selected && x.CanRecycle).ToList();
            if (selected.Count == 0 || !scanned) return;
            string preview = String.Join("\n", selected.Take(6).Select(x => x.Path)) + (selected.Count > 6 ? "\n... and " + (selected.Count - 6) + " more." : "");
            string message = "Move " + selected.Count + " dependency folder(s) (" + Scanner.Size(selected.Sum(x => x.Bytes)) + ") to the Recycle Bin?\n\n" + preview + "\n\nReinstall dependencies before using these projects again.\n\nCancel if Windows offers permanent deletion.";
            if (MessageBox.Show(window, message, "Review selected folders", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            recycling = true; SetBusy(true); int completed = 0; int failed = 0; IntPtr owner = new WindowInteropHelper(window).Handle;
            try
            {
                foreach (Candidate item in selected)
                {
                    SetStatus("Checking and recycling: " + item.Project);
                    try
                    {
                        await RunSta(() => { Scanner.ValidateForRecycle(item.Root, item); RecycleBin.Move(item.Path, owner); });
                        results.Items.Remove(item); completed++;
                    }
                    catch (Exception e)
                    {
                        failed++; item.Selected = false; item.Warning = "Operation incomplete; rescan";
                        results.Warnings.Add(item.Path + ": " + e.Message);
                        break;
                    }
                }
            }
            finally { recycling = false; SetBusy(false); SetStatus(completed + " folder(s) processed." + (failed > 0 ? " Stopped: see Scan notes, then scan again." : "")); }
        }
        private static Task RunSta(Action action)
        {
            var completion = new TaskCompletionSource<bool>();
            var thread = new Thread(() => { try { action(); completion.SetResult(true); } catch (Exception e) { completion.SetException(e); } });
            thread.SetApartmentState(ApartmentState.STA); thread.IsBackground = true; thread.Start(); return completion.Task;
        }

    }
}
