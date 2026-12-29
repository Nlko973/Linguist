using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Linguist.Analysis;

namespace Linguist
{
    public partial class MainWindow : Window
    {
        private CancellationTokenSource _scan;
        private string _lastFolder;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private DateTime _nextRefresh;

        public MainWindow()
        {
            InitializeComponent();
            Results.ChooseRequested += ChooseFolder;
            Results.RefreshRequested += Refresh;
            RepositoryCard.DataContext = ProjectMetadata.Offline;
            License.Text = "GitHub Linguist\n\n" + ReadLicense("License.txt") +
                "\n\nMaterial Icon Theme\n\n" + ReadLicense("Icons.License.txt");
        }

        private static string ReadLicense(string resource)
        {
            using (var stream = typeof(App).Assembly.GetManifestResourceStream("Linguist.Data." + resource))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Length == 2) StartScan(args[1]);
        }

        private async void StartScan(string folder)
        {
            _scan?.Cancel();
            using (var scan = new CancellationTokenSource())
            {
                _scan = scan;
                var token = scan.Token;
                try
                {
                    var name = new DirectoryInfo(folder).Name;
                    Scanning.Text = name;
                    var progress = new Progress<int>(n =>
                    {
                        if (_scan == scan) Scanning.Text = $"{name}   ·   Проверено: {n:N0}";
                    });
                    var task = Task.Run(() => new ProjectScanner().Scan(folder, token, progress), token);
                    // Fast scans go straight to the chart without flashing an intermediate screen.
                    if (await Task.WhenAny(task, Task.Delay(150)) != task && _scan == scan)
                        ShowPanel(Busy);

                    var result = await task;
                    if (_scan != scan) return;
                    Results.Show(result);
                    _lastFolder = result.Folder;
                    ShowPanel(Results);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    if (_scan == scan) ShowPanel(_lastFolder == null ? Welcome : (UIElement)Results);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                           ex is ArgumentException || ex is NotSupportedException ||
                                           ex is System.Security.SecurityException)
                {
                    if (_scan == scan)
                        ShowError("Не удалось открыть папку", "Проверьте путь и права доступа или выберите другую папку.");
                }
                finally
                {
                    if (_scan == scan) _scan = null;
                }
            }
        }

        private void ShowPanel(UIElement panel)
        {
            Busy.Visibility = panel == Busy ? Visibility.Visible : Visibility.Collapsed;
            Welcome.Visibility = panel == Welcome ? Visibility.Visible : Visibility.Collapsed;
            Results.Visibility = panel == Results ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowError(string title, string message)
        {
            Greeting.Text = title;
            Instructions.Text = message;
            _lastFolder = null;
            ShowPanel(Welcome);
        }

        private void ChooseFolder()
        {
            try
            {
                var folder = FolderPicker.Choose(this);
                if (folder != null) StartScan(folder);
            }
            catch (COMException)
            {
                ShowError("Не удалось открыть диалог", "Перетащите папку проекта в это окно.");
            }
        }

        private void Refresh()
        {
            if (_lastFolder != null && _scan == null) StartScan(_lastFolder);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (Info.IsVisible)
            {
                if (e.Key == Key.Escape) Dismiss();
                return;
            }
            if (e.Key == Key.Escape) _scan?.Cancel();
            else if (e.Key == Key.F5) Refresh();
            else if (e.KeyboardDevice.Modifiers == ModifierKeys.Control && e.Key == Key.O) ChooseFolder();
            else if (e.KeyboardDevice.Modifiers == ModifierKeys.Control && e.Key == Key.C && Results.IsVisible) Results.Copy();
            else return;
            e.Handled = true;
        }

        private string DroppedFolder(DragEventArgs e)
        {
            if (Info.IsVisible || !e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            return paths?.Length == 1 && Directory.Exists(paths[0]) ? paths[0] : null;
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            bool valid = DroppedFolder(e) != null;
            DropHint.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDragLeave(object sender, DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;
        private void OnDrop(object sender, DragEventArgs e)
        {
            DropHint.Visibility = Visibility.Collapsed;
            var folder = DroppedFolder(e);
            if (folder != null) StartScan(folder);
            e.Handled = true;
        }

        private async void AboutClick(object sender, RoutedEventArgs e)
        {
            ShowDetails(false);
            Info.Visibility = Visibility.Visible;
            Body.IsEnabled = false;
            DismissButton.Focus();
            if (DateTime.UtcNow < _nextRefresh) return;

            var token = _lifetime.Token;
            _nextRefresh = DateTime.UtcNow.AddSeconds(30);
            var metadata = await Task.Run(() => ProjectMetadata.TryFetchAsync(token));
            if (token.IsCancellationRequested) return;
            if (metadata == null)
            {
                ProjectSource.Text = "Локальные данные";
                return;
            }
            _nextRefresh = DateTime.UtcNow.AddMinutes(10);
            RepositoryCard.DataContext = metadata;
            ProjectSource.Text = "Данные с GitHub";
            if (metadata.Avatar != null) SetPortrait(metadata.Avatar);
        }

        private void SetPortrait(byte[] bytes)
        {
            try
            {
                using (var stream = new MemoryStream(bytes, false))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 160;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    Portrait.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                }
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FormatException ||
                                       ex is ArgumentException || ex is COMException)
            {
                // A failed avatar must leave the bundled portrait intact.
            }
        }

        private void ToggleDetailsClick(object sender, RoutedEventArgs e) => ShowDetails(Details.Visibility != Visibility.Visible);

        private void ShowDetails(bool show)
        {
            RepositoryCard.Visibility = ProjectSource.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Details.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            SectionTitle.Text = show ? "Назад к проекту" : "Об анализе и лицензиях";
            SectionArrow.RenderTransform = show ? new RotateTransform(180) : Transform.Identity;
        }

        private void OpenProject(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception)
            {
                MessageBox.Show(this, "Не удалось открыть браузер.\n" + e.Uri.AbsoluteUri,
                    "Linguist", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void Dismiss()
        {
            Body.IsEnabled = true;
            Info.Visibility = Visibility.Collapsed;
            InfoButton.Focus();
        }

        private void DismissClick(object sender, RoutedEventArgs e) => Dismiss();
        private void CardClick(object sender, MouseButtonEventArgs e) => e.Handled = true;
        private void BackdropClick(object sender, MouseButtonEventArgs e) => Dismiss();
        private void ChooseClick(object sender, RoutedEventArgs e) => ChooseFolder();
        private void CancelClick(object sender, RoutedEventArgs e) => _scan?.Cancel();
        private void OnClosed(object sender, EventArgs e)
        {
            _scan?.Cancel();
            _lifetime.Cancel();
            _lifetime.Dispose();
        }
        private void CloseClick(object sender, RoutedEventArgs e) => Close();
        private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void ZoomClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnStateChanged(object sender, EventArgs e)
        {
            bool maximized = WindowState == WindowState.Maximized;
            Frame.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            ZoomIcon.Data = Geometry.Parse(maximized ? "M0,3 H8 V11 H0 Z M3,3 V0 H11 V8 H8" : "M0,0 H10 V10 H0 Z");
            AutomationProperties.SetName(Zoom, maximized ? "Восстановить" : "Развернуть");
        }
    }
}
