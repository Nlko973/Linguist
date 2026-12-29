using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Linguist.Analysis
{
    internal sealed class ScanResult
    {
        public string Folder { get; }
        public IReadOnlyList<LanguageShare> Languages { get; }
        public long Bytes { get; }
        public int Files { get; }
        public int Unreadable { get; }

        public ScanResult(string folder, IEnumerable<LanguageShare> shares, int unreadable)
        {
            Folder = folder;
            Languages = shares.OrderByDescending(s => s.Bytes)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Bytes = Languages.Sum(s => s.Bytes);
            Files = Languages.Sum(s => s.Files);
            Unreadable = unreadable;
        }
    }

    internal sealed class LanguageShare
    {
        public string Name { get; }
        public string Color { get; }
        public int Files { get; private set; }
        public long Bytes { get; private set; }

        public LanguageShare(Language language)
        {
            Name = language.Name;
            Color = language.Color;
        }

        public void Add(long size)
        {
            Bytes += size;
            Files++;
        }
    }

    internal sealed class ProjectScanner
    {
        // Skip large service directories before reading their contents.
        // Do not skip "bin" or "src/bin" globally: both can contain source files.
        private static readonly HashSet<string> ServiceDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".hg", ".svn", ".vs", ".idea",
            ".venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".gradle", ".nuget",
            ".next", ".nuxt", ".cache", ".yarn", ".tox", ".angular", ".dart_tool"
        };
        private static readonly Lazy<LanguageCatalog> Catalog = new Lazy<LanguageCatalog>(() => new LanguageCatalog());

        public ScanResult Scan(string path, CancellationToken token, IProgress<int> progress = null)
        {
            token.ThrowIfCancellationRequested();
            var root = new DirectoryInfo(path);
            var languages = new Dictionary<string, LanguageShare>(StringComparer.Ordinal);
            var pending = new Stack<(DirectoryInfo Directory, string Relative, FolderRules Parent)>();
            pending.Push((root, "", null));
            var clock = Stopwatch.StartNew();
            var buffer = new byte[16 * 1024];
            int unreadable = 0, visited = 0;
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var (directory, relative, parent) = pending.Pop();
                var rules = FolderRules.Load(directory.FullName, relative, parent);
                bool isDotNet = false;
                try
                {
                    foreach (var item in directory.EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        var child = relative.Length == 0 ? item.Name : relative + "/" + item.Name;
                        if (item is DirectoryInfo subdirectory)
                        {
                            if (ServiceDirectories.Contains(item.Name) || rules.IsIgnored(child, true))
                                continue;
                            if (!rules.MayIncludeVendored && (item.Name == "node_modules" || item.Name == "bower_components"))
                                continue;
                            if (item.Name == "venv" && File.Exists(Path.Combine(item.FullName, "pyvenv.cfg")))
                                continue;
                            if ((item.Name == "obj" || item.Name == "bin") &&
                                (isDotNet || (isDotNet = directory.EnumerateFiles("*.*proj").Any())))
                                continue;
                            if (item.Name == "target" && File.Exists(Path.Combine(directory.FullName, "Cargo.toml")))
                                continue;
                            pending.Push((subdirectory, child, rules));
                            continue;
                        }

                        visited++;
                        if (clock.ElapsedMilliseconds >= 125)
                        {
                            progress?.Report(visited);
                            clock.Restart();
                        }
                        try
                        {
                            var file = (FileInfo)item;
                            if (file.Length == 0 || rules.IsIgnored(child, false))
                                continue;
                            var language = Classify(file, child, rules, buffer);
                            if (language == null)
                                continue;
                            if (!languages.TryGetValue(language.Name, out var share))
                                languages.Add(language.Name, share = new LanguageShare(language));
                            share.Add(file.Length);
                        }
                        catch (Exception ex) when (IsReadError(ex))
                        {
                            unreadable++;
                        }
                    }
                }
                catch (Exception ex) when (parent != null && IsReadError(ex))
                {
                    unreadable++;
                }
            }
            token.ThrowIfCancellationRequested();
            return new ScanResult(root.FullName, languages.Values, unreadable);
        }

        private static bool IsReadError(Exception ex) =>
            ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException;

        private static Language Classify(FileInfo file, string path, FolderRules rules, byte[] buffer)
        {
            var catalog = Catalog.Value;
            var vendored = catalog.IsVendored(path);
            var documentation = catalog.IsDocumentation(path);
            if (rules.Excluded(path, false, vendored, documentation))
                return null;

            var sample = ReadSample(file, buffer);
            if (sample == null || (IsGenerated(file, sample) && rules.Excluded(path, true, vendored, documentation)))
                return null;

            var language = catalog.Detect(file.Name, sample, rules.LanguageOverride(path));
            if (language == null || !(rules.Detectable(path) ?? language.Detectable))
                return null;
            return language.Group ?? language;
        }

        private static string ReadSample(FileInfo file, byte[] buffer)
        {
            int count;
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
                count = stream.Read(buffer, 0, buffer.Length);

            if (count == 0) return null;
            Encoding encoding = Encoding.UTF8;
            int prefix = 0;
            if (count >= 2 && buffer[0] == 0xff && buffer[1] == 0xfe)
            {
                encoding = Encoding.Unicode;
                prefix = 2;
            }
            else if (count >= 2 && buffer[0] == 0xfe && buffer[1] == 0xff)
            {
                encoding = Encoding.BigEndianUnicode;
                prefix = 2;
            }
            else if (count >= 3 && buffer[0] == 0xef && buffer[1] == 0xbb && buffer[2] == 0xbf)
                prefix = 3;
            else if (Array.IndexOf(buffer, (byte)0, 0, count) >= 0)
                return null;

            string text = encoding.GetString(buffer, prefix, count - prefix);
            int controls = 0;
            foreach (char c in text)
            {
                if (c == '\0') return null;
                if (c < ' ' && c != '\n' && c != '\r' && c != '\t' && c != '\f')
                    controls++;
            }
            return controls * 10 > text.Length ? null : text;
        }

        private static readonly Regex GeneratedName = new Regex(
            @"(^TemporaryGeneratedFile_|\.(designer|generated|g|g\.i)\.(cs|vb)$|\.g\.dart$|\.pb\.(go|cc|h)$|_pb2(_grpc)?\.py$|\.js\.map$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex GeneratedHeader = new Regex(
            @"^[ \t]*(?://+|/\*+|\*|#|--|')\s*(<auto-?generated\b|Code generated[^\r\n]*DO NOT EDIT\b|Generated by (?:the protocol buffer compiler|Cython|ANTLR|PEG\.js)|GENERATED CODE\s*-\s*DO NOT MODIFY)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static bool IsGenerated(FileInfo file, string sample)
        {
            if (file.Extension.Equals(".go", StringComparison.OrdinalIgnoreCase) &&
                (sample.StartsWith("// Code generated ", StringComparison.Ordinal) ||
                 sample.IndexOf("\n// Code generated ", 0, Math.Min(2048, sample.Length), StringComparison.Ordinal) >= 0))
                return true;
            if (GeneratedName.IsMatch(file.Name) || GeneratedHeader.Match(sample, 0, Math.Min(2048, sample.Length)).Success)
                return true;
            if (!file.Extension.Equals(".js", StringComparison.OrdinalIgnoreCase) &&
                !file.Extension.Equals(".css", StringComparison.OrdinalIgnoreCase))
                return false;
            int lines = sample.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1;
            foreach (char c in sample)
                if (c == '\n') lines++;
            return sample.Length > 111 * lines;
        }
    }
}
