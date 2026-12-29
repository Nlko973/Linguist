using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Linguist.Views
{
    internal static class LanguageIcons
    {
        private const int Cell = 40;
        private static readonly Dictionary<string, int> Index = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly BitmapSource Atlas;

        static LanguageIcons()
        {
            var assembly = typeof(LanguageIcons).Assembly;
            using (var stream = assembly.GetManifestResourceStream("Linguist.Data.Icons.png"))
                Atlas = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            using (var stream = assembly.GetManifestResourceStream("Linguist.Data.Icons.txt"))
            using (var reader = new StreamReader(stream))
            {
                string name;
                while ((name = reader.ReadLine()) != null)
                    Index.Add(name, Index.Count);
            }
        }

        public static ImageSource Get(string name, Color color)
        {
            if (Index.TryGetValue(name, out int index))
            {
                int columns = Atlas.PixelWidth / Cell;
                var icon = new CroppedBitmap(Atlas, new Int32Rect(index % columns * Cell, index / columns * Cell, Cell, Cell));
                icon.Freeze();
                return icon;
            }
            // Some languages have no logo in the source library. Keep their mark legible on a white chart.
            string label = name.Length <= 3 ? name : name.Substring(0, 2).Trim().ToUpperInvariant();
            var background = new SolidColorBrush(Color.FromArgb(52, color.R, color.G, color.B));
            var ink = new SolidColorBrush(Color.FromRgb((byte)(color.R / 2), (byte)(color.G / 2), (byte)(color.B / 2)));
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), label.Length == 3 ? 9 : 11, ink, 1);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRoundedRectangle(background, null, new Rect(0, 0, 24, 24), 6, 6);
                context.DrawText(text, new Point((24 - text.Width) / 2, (24 - text.Height) / 2));
            }
            var result = new DrawingImage(drawing);
            result.Freeze();
            return result;
        }
    }
}
