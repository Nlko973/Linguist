using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Linguist.Analysis
{
    internal sealed class FolderRules
    {
        private readonly string prefix;
        private readonly FolderRules parent;
        private readonly IgnoreRule[] ignores;
        private readonly AttributeRule[] attributes;
        private readonly bool hasIgnores;
        private readonly bool hasAttributes;
        public bool MayIncludeVendored { get; }

        private FolderRules(string relativeDirectory, FolderRules parent,
            IgnoreRule[] ignores, AttributeRule[] attributes)
        {
            prefix = relativeDirectory.Length == 0 ? "" : relativeDirectory + "/";
            this.parent = parent;
            this.ignores = ignores;
            this.attributes = attributes;
            hasIgnores = ignores.Length != 0 || (parent?.hasIgnores ?? false);
            hasAttributes = attributes.Length != 0 || (parent?.hasAttributes ?? false);
            MayIncludeVendored = (parent?.MayIncludeVendored ?? false) || Array.Exists(attributes,
                rule => rule.Values.TryGetValue("linguist-vendored", out var value)
                     && bool.TryParse(value, out var enabled) && !enabled);
        }

        public static FolderRules Load(string absoluteDirectory, string relativeDirectory, FolderRules parent)
        {
            var ignores = ReadRules(Path.Combine(absoluteDirectory, ".gitignore"), ParseIgnore);
            var attributes = ReadRules(Path.Combine(absoluteDirectory, ".gitattributes"), ParseAttributes);
            if (parent != null && ignores.Length == 0 && attributes.Length == 0)
                return parent;

            return new FolderRules(relativeDirectory, parent, ignores, attributes);
        }

        public bool IsIgnored(string relativePath, bool isDirectory)
        {
            if (!hasIgnores)
                return false;

            while (relativePath.Length != 0)
            {
                if (MatchesIgnoreRule(relativePath, isDirectory))
                    return true;

                int slash = relativePath.LastIndexOf('/');
                if (slash < 0)
                    break;

                // A negation cannot bring a file back from an ignored parent directory.
                relativePath = relativePath.Substring(0, slash);
                isDirectory = true;
            }

            return false;
        }

        private bool MatchesIgnoreRule(string relativePath, bool isDirectory)
        {
            for (var scope = this; scope != null && scope.hasIgnores; scope = scope.parent)
            {
                if (scope.ignores.Length == 0 || !relativePath.StartsWith(scope.prefix, StringComparison.Ordinal))
                    continue;

                var name = relativePath.Substring(scope.prefix.Length);
                for (int i = scope.ignores.Length - 1; i >= 0; i--)
                {
                    var rule = scope.ignores[i];
                    if ((!rule.DirectoryOnly || isDirectory) && rule.Pattern.Matches(name))
                        return !rule.Negated;
                }
            }

            return false;
        }

        public string LanguageOverride(string relativePath) => GetAttribute(relativePath, "linguist-language");

        public bool? Detectable(string relativePath) => GetFlag(relativePath, "linguist-detectable");

        public bool? Excluded(string relativePath)
        {
            var generated = GetFlag(relativePath, "linguist-generated");
            var vendored = GetFlag(relativePath, "linguist-vendored");
            var documentation = GetFlag(relativePath, "linguist-documentation");
            if (generated == true || vendored == true || documentation == true)
                return true;
            if (generated == false || vendored == false || documentation == false)
                return false;
            return null;
        }

        public bool Excluded(string relativePath, bool generated, bool vendored, bool documentation)
        {
            return (GetFlag(relativePath, "linguist-generated") ?? generated)
                || (GetFlag(relativePath, "linguist-vendored") ?? vendored)
                || (GetFlag(relativePath, "linguist-documentation") ?? documentation);
        }

        private bool? GetFlag(string relativePath, string attribute)
        {
            return bool.TryParse(GetAttribute(relativePath, attribute), out bool value) ? value : (bool?)null;
        }

        private string GetAttribute(string relativePath, string attribute)
        {
            for (var scope = this; scope != null && scope.hasAttributes; scope = scope.parent)
            {
                if (scope.attributes.Length == 0 || !relativePath.StartsWith(scope.prefix, StringComparison.Ordinal))
                    continue;

                var name = relativePath.Substring(scope.prefix.Length);
                for (int i = scope.attributes.Length - 1; i >= 0; i--)
                {
                    var rule = scope.attributes[i];
                    if (rule.Values.TryGetValue(attribute, out string value) && rule.Pattern.Matches(name))
                        return value;
                }
            }

            return null;
        }

        private static T[] ReadRules<T>(string path, Func<string, T> parse) where T : class
        {
            var rules = new List<T>();
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > 1024 * 1024)
                    return rules.ToArray();

                foreach (string line in File.ReadLines(path))
                {
                    if (line.Length > 4096 || line.IndexOf('\0') >= 0)
                        continue;

                    var rule = parse(line);
                    if (rule != null)
                        rules.Add(rule);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return rules.ToArray();
        }

        private static IgnoreRule ParseIgnore(string line)
        {
            string pattern = TrimUnescapedSpaces(line);
            if (pattern.Length == 0 || pattern[0] == '#')
                return null;

            bool negated = pattern[0] == '!';
            if (negated)
                pattern = pattern.Substring(1);

            bool directoryOnly = pattern.EndsWith("/", StringComparison.Ordinal);
            if (directoryOnly)
                pattern = pattern.Substring(0, pattern.Length - 1);

            var glob = Glob.Create(pattern);
            return glob == null ? null : new IgnoreRule(glob, directoryOnly, negated);
        }

        private static string TrimUnescapedSpaces(string line)
        {
            int end = line.Length;
            while (end > 0 && line[end - 1] == ' ')
            {
                int escapeStart = end - 1;
                while (escapeStart > 0 && line[escapeStart - 1] == '\\')
                    escapeStart--;

                if ((end - 1 - escapeStart) % 2 == 1)
                    break;
                end--;
            }
            return line.Substring(0, end);
        }

        private static AttributeRule ParseAttributes(string line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == '!' ||
                line.StartsWith("[attr]", StringComparison.Ordinal))
                return null;

            int end = 0;
            string pattern;
            if (line[0] == '"')
            {
                pattern = ReadQuotedPattern(line, out end);
                if (pattern == null || pattern.StartsWith("!", StringComparison.Ordinal))
                    return null;
            }
            else
            {
                while (end < line.Length && line[end] != ' ' && line[end] != '\t')
                    end++;
                pattern = line.Substring(0, end);
            }

            if (pattern.EndsWith("/", StringComparison.Ordinal) || end == line.Length)
                return null;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string token in line.Substring(end).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                char marker = token[0];
                int equals = token.IndexOf('=');
                string key = marker == '!' || marker == '-'
                    ? token.Substring(1)
                    : equals < 0 ? token : token.Substring(0, equals);

                switch (key)
                {
                    case "linguist-language":
                        values[key] = equals < 0 ? null : token.Substring(equals + 1);
                        break;
                    case "linguist-detectable":
                    case "linguist-generated":
                    case "linguist-vendored":
                    case "linguist-documentation":
                        values[key] = marker == '!' ? null : marker == '-' ? "false"
                            : equals < 0 ? "true" : token.Substring(equals + 1);
                        break;
                }
            }

            var glob = values.Count == 0 ? null : Glob.Create(pattern);
            return glob == null ? null : new AttributeRule(glob, values);
        }

        private static string ReadQuotedPattern(string line, out int end)
        {
            end = 0;
            var pattern = new StringBuilder();
            for (int i = 1; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    end = i + 1;
                    return end == line.Length || char.IsWhiteSpace(line[end]) ? pattern.ToString() : null;
                }

                if (c == '\\')
                {
                    if (++i == line.Length)
                        return null;
                    switch (line[i])
                    {
                        case '\\': c = '\\'; break;
                        case '"': c = '"'; break;
                        case 't': c = '\t'; break;
                        default: return null;
                    }
                }
                pattern.Append(c);
            }
            return null;
        }

        private sealed class IgnoreRule
        {
            public readonly Glob Pattern;
            public readonly bool DirectoryOnly;
            public readonly bool Negated;

            public IgnoreRule(Glob pattern, bool directoryOnly, bool negated)
            {
                Pattern = pattern;
                DirectoryOnly = directoryOnly;
                Negated = negated;
            }
        }

        private sealed class AttributeRule
        {
            public readonly Glob Pattern;
            public readonly Dictionary<string, string> Values;

            public AttributeRule(Glob pattern, Dictionary<string, string> values)
            {
                Pattern = pattern;
                Values = values;
            }
        }

        private sealed class Glob
        {
            private readonly Regex regex;
            private readonly bool basenameOnly;

            private Glob(Regex regex, bool basenameOnly)
            {
                this.regex = regex;
                this.basenameOnly = basenameOnly;
            }

            public bool Matches(string path)
            {
                if (basenameOnly)
                    path = path.Substring(path.LastIndexOf('/') + 1);

                try { return regex.IsMatch(path); }
                catch (RegexMatchTimeoutException) { return false; }
            }

            public static Glob Create(string pattern)
            {
                bool basenameOnly = pattern.IndexOf('/') < 0;
                if (pattern.StartsWith("/", StringComparison.Ordinal))
                    pattern = pattern.Substring(1);
                if (pattern.Length == 0)
                    return null;

                var expression = new StringBuilder(@"\A");
                for (int i = 0; i < pattern.Length; i++)
                {
                    char c = pattern[i];
                    switch (c)
                    {
                        case '*':
                            int first = i;
                            while (i + 1 < pattern.Length && pattern[i + 1] == '*')
                                i++;

                            bool atEnd = i + 1 == pattern.Length;
                            bool wholeSegment = i > first && (first == 0 || pattern[first - 1] == '/')
                                && (atEnd || pattern[i + 1] == '/');
                            if (!wholeSegment || basenameOnly)
                                expression.Append("[^/]*");
                            else if (atEnd)
                                expression.Append(@"[\s\S]*");
                            else
                            {
                                expression.Append("(?:[^/]+/)*");
                                i++;
                            }
                            break;
                        case '?':
                            expression.Append("[^/]");
                            break;
                        case '[':
                            if (!AppendClass(pattern, ref i, expression))
                                return null;
                            break;
                        case '\\':
                            if (++i == pattern.Length)
                                return null;
                            expression.Append(Regex.Escape(pattern[i].ToString()));
                            break;
                        default:
                            expression.Append(Regex.Escape(c.ToString()));
                            break;
                    }
                }

                expression.Append(@"\z");
                try
                {
                    return new Glob(new Regex(expression.ToString(), RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(20)), basenameOnly);
                }
                catch (ArgumentException) { return null; }
            }

            private static bool AppendClass(string pattern, ref int index, StringBuilder expression)
            {
                int i = index + 1;
                expression.Append("(?!/)[");
                if (i < pattern.Length && (pattern[i] == '!' || pattern[i] == '^'))
                {
                    expression.Append('^');
                    i++;
                }

                int first = i;
                for (; i < pattern.Length; i++)
                {
                    char c = pattern[i];
                    if (c == ']' && i > first)
                    {
                        expression.Append(']');
                        index = i;
                        return true;
                    }

                    if (c == '[' && i + 1 < pattern.Length && pattern[i + 1] == ':')
                    {
                        int end = pattern.IndexOf(":]", i + 2, StringComparison.Ordinal);
                        if (end < 0 || !AppendNamedClass(pattern.Substring(i + 2, end - i - 2), expression))
                            return false;
                        i = end + 1;
                        continue;
                    }

                    bool escaped = c == '\\';
                    if (escaped)
                    {
                        if (++i == pattern.Length)
                            return false;
                        c = pattern[i];
                    }

                    if (c == '[' || c == ']' || c == '\\' || c == '^' || (c == '-' && escaped))
                        expression.Append('\\');
                    expression.Append(c);
                }
                return false;
            }

            private static bool AppendNamedClass(string name, StringBuilder expression)
            {
                string members;
                switch (name)
                {
                    case "alnum": members = "A-Za-z0-9"; break;
                    case "alpha": members = "A-Za-z"; break;
                    case "blank": members = @" \t"; break;
                    case "cntrl": members = @"\x00-\x1f\x7f"; break;
                    case "digit": members = "0-9"; break;
                    case "graph": members = @"\x21-\x7e"; break;
                    case "lower": members = "a-z"; break;
                    case "print": members = @"\x20-\x7e"; break;
                    case "punct": members = @"\x21-\x2f\x3a-\x40\x5b-\x60\x7b-\x7e"; break;
                    case "space": members = @"\x09-\x0d "; break;
                    case "upper": members = "A-Z"; break;
                    case "xdigit": members = "A-Fa-f0-9"; break;
                    default: return false;
                }
                expression.Append(members);
                return true;
            }
        }
    }
}
