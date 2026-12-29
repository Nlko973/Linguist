using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Linguist.Analysis
{
    internal sealed partial class LanguageCatalog
    {
        private static readonly Regex EmacsModeline = SafeRegex(
            @"(?i)-\*-[ \t]*(?:(?:[^;\r\n]*;[ \t]*)*mode[ \t]*:[ \t]*)?(?<language>[^:; \t\r\n]+)[ \t]*(?:;[^\r\n]*?)?-\*-");
        private static readonly Regex VimModeline = SafeRegex(
            @"(?:^|[ \t])(?:[vV]im(?:[<=>]?\d+)?|vi|ex):[^\r\n]*?(?:^|[: \t])(?:filetype|ft|syntax)[ \t]*=(?<language>[\w+-]+)");
        private static readonly Regex ShebangWords = SafeRegex(@"[^\s""']+|""[^""]*""|'[^']*'");
        private static readonly Regex InterpreterVersion = SafeRegex(@"(?:\.\d+)+\z");
        private static readonly Regex ShellExec = SafeRegex(@"\bexec[ \t]+(\w+)[\s""']+\$0[\s""']+\$@");
        private static readonly Regex XmlDeclaration = SafeRegex(@"\A\s*<\?xml[ \t]+version[ \t]*=");
        private static readonly char[] PathSeparators = { '/', '\\' };
        private static readonly Dictionary<string, string> AmbiguousDefaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".as"] = "ActionScript",
            [".asm"] = "Assembly",
            [".d"] = "D",
            [".fs"] = "F#",
            [".l"] = "Lex",
            [".m"] = "MATLAB",
            [".ml"] = "OCaml",
            [".pl"] = "Perl",
            [".rs"] = "Rust",
            [".s"] = "Assembly",
            [".v"] = "Verilog",
        };

        public Language Detect(string fileName, string sample, string languageOverride = null)
        {
            Language chosen = FindLanguage(languageOverride);
            if (chosen != null)
                return chosen;
            if (string.IsNullOrEmpty(fileName))
                return null;

            string name = BaseName(fileName);
            sample = (sample ?? string.Empty).TrimStart('\ufeff');
            string header = Header(sample);
            chosen = ReadModeline(header);
            if (chosen != null)
                return chosen;

            _fileNames.TryGetValue(name, out var candidates);
            if (candidates?.Count == 1)
                return candidates[0];

            string interpreter = GetInterpreter(header);
            if (interpreter != null && _interpreters.TryGetValue(interpreter, out var scripts))
            {
                candidates = Refine(candidates, scripts);
                if (candidates.Count == 1)
                    return candidates[0];
            }

            string extension = null;
            List<Rule> rules = null;
            List<Language> byExtension = null;
            for (int dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
            {
                string suffix = name.Substring(dot);
                if (rules == null)
                    _heuristics.TryGetValue(suffix, out rules);
                if (extension == null && _extensions.TryGetValue(suffix, out byExtension))
                    extension = suffix;
                if (rules != null && extension != null)
                    break;
            }

            if (extension != null && !_generic.Contains(extension))
            {
                candidates = Refine(candidates, byExtension);
                if (candidates.Count == 1)
                    return candidates[0];
            }

            if ((candidates == null || candidates.Count == 0) && XmlDeclaration.IsMatch(header))
                return _languages["XML"];

            if (rules != null)
            {
                try
                {
                    if (sample.IndexOf('\r') >= 0)
                        sample = sample.Replace("\r\n", "\n");
                    foreach (Rule rule in rules)
                        if (rule.Matches(sample))
                            return SelectCandidate(rule.Languages, extension);
                }
                catch (RegexMatchTimeoutException)
                {
                    // A long or malformed source line can exhaust the regex match budget.
                }
            }

            return SelectCandidate(candidates, extension);
        }

        private Language FindLanguage(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            name = name.Trim();
            return _languages.TryGetValue(name, out var result) || _aliases.TryGetValue(name, out result)
                ? result
                : null;
        }

        private Language ReadModeline(string header)
        {
            if (header.IndexOf("UseVimball", StringComparison.Ordinal) >= 0)
                return null;
            try
            {
                if (header.IndexOf("-*-", StringComparison.Ordinal) >= 0)
                {
                    Match emacs = EmacsModeline.Match(header);
                    if (emacs.Success)
                        return FindLanguage(emacs.Groups["language"].Value);
                }
                if (header.IndexOf(':') >= 0)
                {
                    Match vim = VimModeline.Match(header);
                    if (vim.Success)
                        return FindLanguage(vim.Groups["language"].Value);
                }
                return null;
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }

        private static string GetInterpreter(string header)
        {
            if (!header.StartsWith("#!", StringComparison.Ordinal))
                return null;

            int lineEnd = header.IndexOf('\n');
            string line = header.Substring(2, (lineEnd >= 0 ? lineEnd : header.Length) - 2);
            try
            {
                Match token = ShebangWords.Match(line);
                if (!token.Success)
                    return null;
                string script = BaseName(token.Value.Trim('"', '\''));
                if (script == "env")
                {
                    while ((token = token.NextMatch()).Success)
                    {
                        string word = token.Value.Trim('"', '\'');
                        if (word == "-u" || word == "--unset" || word == "-C" || word == "--chdir" ||
                            word == "-a" || word == "--argv0")
                        {
                            token = token.NextMatch();
                            if (!token.Success)
                                return null;
                        }
                        else if (!word.StartsWith("-", StringComparison.Ordinal) && word.IndexOf('=') < 0)
                        {
                            script = BaseName(word);
                            break;
                        }
                    }
                    if (script == "env")
                        return null;
                }
                if (script == "osascript" && line.IndexOf(" -l", StringComparison.Ordinal) >= 0)
                    return null;
                if (script == "sh")
                {
                    Match exec = ShellExec.Match(header);
                    if (exec.Success)
                        script = exec.Groups[1].Value;
                }
                return InterpreterVersion.Replace(script, string.Empty);
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }

        private static List<Language> Refine(List<Language> current, List<Language> next)
        {
            if (current == null || current.Count == 0)
                return next;
            var common = new List<Language>();
            foreach (Language language in current)
                if (next.Contains(language))
                    common.Add(language);
            return common.Count > 0 ? common : current;
        }

        private static Language SelectCandidate(IList<Language> candidates, string extension)
        {
            if (candidates == null || candidates.Count == 0)
                return null;
            if (extension != null && AmbiguousDefaults.TryGetValue(extension, out string name))
                foreach (Language language in candidates)
                    if (language.Name == name)
                        return language;
            foreach (Language language in candidates)
                if (language.Popular)
                    return language;
            return candidates[0];
        }

        private static string BaseName(string path) => path.Substring(path.LastIndexOfAny(PathSeparators) + 1);

        private static string Header(string sample)
        {
            int lines = 0;
            for (int i = 0; i < sample.Length; i++)
                if (sample[i] == '\n' && ++lines == 5)
                    return sample.Substring(0, i);
            return sample;
        }
    }
}
