using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Linguist.Analysis
{
    internal sealed class Language
    {
        internal Language(string name, string color, bool detectable, bool popular)
        {
            Name = name;
            Color = string.IsNullOrEmpty(color) ? "#8492A6" : color;
            Detectable = detectable;
            Popular = popular;
            Group = this;
        }

        public string Name { get; }
        public string Color { get; }
        public bool Detectable { get; }
        public Language Group { get; internal set; }
        internal bool Popular { get; }
    }

    internal sealed partial class LanguageCatalog
    {
        private readonly Dictionary<string, Language> _languages = NewIndex<Language>();
        private readonly Dictionary<string, Language> _aliases = NewIndex<Language>();
        private readonly Dictionary<string, List<Language>> _fileNames = NewIndex<List<Language>>();
        private readonly Dictionary<string, List<Language>> _extensions = NewIndex<List<Language>>();
        private readonly Dictionary<string, List<Language>> _interpreters = NewIndex<List<Language>>();
        private readonly Dictionary<string, List<Rule>> _heuristics = NewIndex<List<Rule>>();
        private readonly HashSet<string> _generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Regex _vendored;
        private readonly Regex _documentation;

        public IEnumerable<Language> Languages => _languages.Values;

        public LanguageCatalog()
        {
            var groups = new Dictionary<Language, string>();
            var vendored = new List<string>();
            var documentation = new List<string>();
            using (var stream = typeof(LanguageCatalog).Assembly.GetManifestResourceStream("Linguist.Data.LanguageCatalog.gz")
                ?? throw new InvalidDataException("Missing language catalog"))
            using (var unzip = new GZipStream(stream, CompressionMode.Decompress))
            using (var reader = new StreamReader(unzip, Encoding.UTF8))
            {
                List<Rule> rules = null;
                Rule rule = null;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] parts = line.Split('\t');
                    switch (parts[0])
                    {
                        case "#":
                            break;
                        case "L":
                            ReadLanguage(parts, groups);
                            break;
                        case "G":
                            _generic.UnionWith(SplitList(parts[1]));
                            break;
                        case "E":
                            rules = new List<Rule>();
                            foreach (string extension in SplitList(parts[1]))
                                _heuristics.Add(extension, rules);
                            break;
                        case "R":
                            rule = new Rule(Array.ConvertAll(SplitList(parts[1]), name => _languages[name]));
                            rules.Add(rule);
                            break;
                        case "P":
                        case "N":
                            rule.Conditions.Add(new Condition(SafeRegex(parts[1]), parts[0] == "N"));
                            break;
                        case "V":
                            vendored.Add("(?:" + parts[1] + ")");
                            break;
                        case "D":
                            documentation.Add("(?:" + parts[1] + ")");
                            break;
                        default:
                            throw new InvalidDataException("Unknown language catalog row: " + parts[0]);
                    }
                }
            }

            foreach (var group in groups)
                group.Key.Group = _languages[group.Value];
            _vendored = SafeRegex(string.Join("|", vendored));
            _documentation = SafeRegex(string.Join("|", documentation));
        }

        public bool IsVendored(string relativePath) => MatchesPath(_vendored, relativePath);

        public bool IsDocumentation(string relativePath) => MatchesPath(_documentation, relativePath);

        private void ReadLanguage(string[] parts, Dictionary<Language, string> groups)
        {
            var language = new Language(parts[1], parts[2], parts[3] == "1", parts[4] == "1");
            _languages.Add(language.Name, language);
            if (parts[5].Length != 0)
                groups.Add(language, parts[5]);
            _aliases[language.Name.Replace(' ', '-')] = language;
            foreach (string alias in SplitList(parts[6]))
                _aliases[alias] = language;
            AddKeys(_extensions, parts[7], language);
            AddKeys(_fileNames, parts[8], language);
            AddKeys(_interpreters, parts[9], language);
        }

        private static void AddKeys(Dictionary<string, List<Language>> index, string field, Language language)
        {
            foreach (string key in SplitList(field))
            {
                if (!index.TryGetValue(key, out var languages))
                    index.Add(key, languages = new List<Language>());
                if (!languages.Contains(language))
                    languages.Add(language);
            }
        }

        private static Dictionary<string, T> NewIndex<T>() =>
            new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);

        private static string[] SplitList(string field) =>
            field.Split(new[] { '\x1f' }, StringSplitOptions.RemoveEmptyEntries);

        private static Regex SafeRegex(string pattern) =>
            new Regex(pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(20));

        private static bool MatchesPath(Regex regex, string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            try
            {
                return regex.IsMatch(path.Replace('\\', '/'));
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        private sealed class Rule
        {
            public Rule(Language[] languages)
            {
                Languages = languages;
            }

            public Language[] Languages { get; }
            public List<Condition> Conditions { get; } = new List<Condition>();

            public bool Matches(string sample)
            {
                foreach (Condition condition in Conditions)
                    if (condition.Pattern.IsMatch(sample) == condition.Negated)
                        return false;
                return true;
            }
        }

        private sealed class Condition
        {
            public Condition(Regex pattern, bool negated)
            {
                Pattern = pattern;
                Negated = negated;
            }

            public Regex Pattern { get; }
            public bool Negated { get; }
        }
    }
}
