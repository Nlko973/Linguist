using System;
using System.Globalization;

namespace Linguist
{
    internal static class Display
    {
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        private static readonly string[] Units = { "Б", "КБ", "МБ", "ГБ", "ТБ" };

        public static string Size(long bytes)
        {
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < Units.Length - 1)
            {
                unit++;
                size /= 1024;
            }
            return size.ToString("0.#", Russian) + " " + Units[unit];
        }

        public static string Files(int count)
        {
            int digit = count % 10;
            string word = count % 100 >= 11 && count % 100 <= 14 ? "файлов"
                : digit == 1 ? "файл" : digit >= 2 && digit <= 4 ? "файла" : "файлов";
            return count.ToString("N0", Russian) + " " + word;
        }

        public static string Percent(long bytes, long total)
        {
            double percent = 100.0 * bytes / total;
            if (percent < 0.1) return "< 0,1 %";
            if (bytes < total && percent >= 99.95) return "> 99,9 %";
            return Math.Round(percent, 1, MidpointRounding.AwayFromZero).ToString("0.#", Russian) + " %";
        }
    }
}
