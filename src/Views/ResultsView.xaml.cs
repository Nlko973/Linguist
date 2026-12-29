using System;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Linguist.Analysis;

namespace Linguist.Views
{
    public partial class ResultsView : UserControl
    {
        private readonly DispatcherTimer _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private Row[] _rows;
        internal event Action ChooseRequested;
        internal event Action RefreshRequested;

        public ResultsView()
        {
            InitializeComponent();
            _copyTimer.Tick += (s, e) => ResetCopy();
        }

        internal void Show(ScanResult result)
        {
            ResetCopy();
            FolderName.Text = new DirectoryInfo(result.Folder).Name;
            Project.ToolTip = FolderPath.Text = result.Folder;
            bool empty = result.Languages.Count == 0;
            Chart.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            Empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            EmptyNote.Text = result.Unreadable == 0
                ? "В этой папке нет распознанных исходников. Попробуйте выбрать другой проект."
                : $"Не удалось прочитать часть файлов или папок ({result.Unreadable}). Проверьте права доступа.";
            Warnings.Text = result.Unreadable > 0 ? $"Недоступно объектов: {result.Unreadable}" : "";
            Totals.Text = $"{Display.Files(result.Files)}   ·   {Display.Size(result.Bytes)}";
            Count.Text = result.Languages.Count.ToString();

            Bar.Children.Clear();
            Bar.ColumnDefinitions.Clear();
            bool singleColumn = result.Languages.Count <= 4;
            Legend.ItemsPanel = (ItemsPanelTemplate)Legend.FindResource(singleColumn ? "List" : "Columns");
            VerticalAlignment = singleColumn && !empty ? VerticalAlignment.Center : VerticalAlignment.Stretch;
            _rows = result.Languages.Select((share, i) => new Row(share, result.Bytes, i, singleColumn)).ToArray();
            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                Bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Bytes, GridUnitType.Star) });
                Grid.SetColumn(row.Segment, i);
                Bar.Children.Add(row.Segment);
            }
            Legend.ItemsSource = _rows;
            Scroll.ScrollToTop();
            LayoutBar();
        }

        private void LayoutBar()
        {
            if (_rows == null || _rows.Length == 0) return;
            var size = Bar.RenderSize;
            Bar.Clip = new RectangleGeometry(new Rect(size), 8, 8);
            double total = _rows.Sum(row => (double)row.Bytes);
            for (int i = 0; i < _rows.Length; i++)
            {
                // Narrow slices should not disappear behind the white dividers.
                double width = size.Width * _rows[i].Bytes / total;
                double gap = i == _rows.Length - 1 ? 0 : Math.Min(2, width * .18);
                _rows[i].Segment.Margin = new Thickness(0, 0, gap, 0);
                _rows[i].Segment.Child.Visibility = width > 40 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void BarSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBar();

        private void RowEnter(object sender, MouseEventArgs e)
        {
            if (!(sender is Border border) || !(border.DataContext is Row hovered)) return;
            foreach (var row in _rows)
                row.Segment.Opacity = row == hovered ? 1 : .35;
        }

        private void RowLeave(object sender, MouseEventArgs e)
        {
            foreach (var row in _rows)
                row.Segment.Opacity = 1;
        }

        private void ResetCopy()
        {
            _copyTimer.Stop();
            CopySymbol.Data = (Geometry)FindResource("CopyIcon");
            CopyCaption.Text = "Скопировать";
        }

        internal void Copy()
        {
            if (_rows == null || _rows.Length == 0) return;
            ResetCopy();
            try
            {
                Clipboard.SetText(FolderName.Text + Environment.NewLine +
                    string.Join(Environment.NewLine, _rows.Select(row => row.Hint)) + Environment.NewLine +
                    "Всего   " + Totals.Text);
                CopySymbol.Data = (Geometry)FindResource("CheckIcon");
                CopyCaption.Text = "Скопировано";
            }
            catch (ExternalException)
            {
                CopyCaption.Text = "Буфер занят";
            }
            _copyTimer.Start();
        }

        private void CopyClick(object sender, RoutedEventArgs e) => Copy();
        private void ChooseClick(object sender, RoutedEventArgs e) => ChooseRequested?.Invoke();
        private void RefreshClick(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();

        private sealed class Row
        {
            public string Name { get; }
            public string Percent { get; }
            public string Details { get; }
            public string Hint => $"{Name}   {Percent}   ·   {Details}";
            public long Bytes { get; }
            public Brush Brush { get; }
            public Thickness Spacing { get; }
            public ImageSource Icon { get; }
            public Border Segment { get; }

            public Row(LanguageShare share, long total, int index, bool singleColumn)
            {
                Bytes = share.Bytes;
                Name = share.Name;
                var color = (Color)ColorConverter.ConvertFromString(share.Color);
                Icon = LanguageIcons.Get(Name, color);
                Brush = new SolidColorBrush(color);
                Brush.Freeze();
                Percent = Display.Percent(share.Bytes, total);
                Details = $"{Display.Files(share.Files)}  ·  {Display.Size(share.Bytes)}";
                if (!singleColumn)
                    Spacing = index % 2 == 0 ? new Thickness(0, 0, 22, 0) : new Thickness(22, 0, 0, 0);
                var image = new Image { Source = Icon, Width = 16, Height = 16 };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                Segment = new Border
                {
                    Background = Brush,
                    ToolTip = Hint,
                    Child = new Border
                    {
                        Background = Brushes.White,
                        Width = 23, Height = 23, CornerRadius = new CornerRadius(7),
                        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                        Child = image
                    }
                };
            }
        }
    }
}
