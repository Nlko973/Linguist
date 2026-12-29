using System;
using System.IO;
using Linguist.Analysis;

namespace Linguist.Tests
{
    internal static class FolderRulesTests
    {
        public static void Run()
        {
            string directory = Path.Combine(Path.GetTempPath(), "linguist-rules-" + Guid.NewGuid().ToString("N"));
            string nestedDirectory = Path.Combine(directory, "src");
            Directory.CreateDirectory(nestedDirectory);
            try
            {
                File.WriteAllLines(Path.Combine(directory, ".gitignore"), new[]
                {
                    "# comment", "*.log", "!keep.log", "/root-only", "build/", "!build/keep.cs",
                    "assets/**/cache?.[ch]", "tmp/**", "test[[:digit:]].txt", @"\#notes",
                    @"\!literal", @"escaped\ ", "trim-this   ", "invalid["
                });
                File.WriteAllLines(Path.Combine(nestedDirectory, ".gitignore"), new[]
                {
                    "!debug.log", "/private.cs"
                });
                File.WriteAllLines(Path.Combine(directory, ".gitattributes"), new[]
                {
                    "*.txt linguist-detectable", "*.js linguist-generated",
                    "third-party/** linguist-vendored", "docs/** linguist-documentation",
                    "custom.js -linguist-generated linguist-language=TypeScript",
                    "third-party/custom.js -linguist-generated",
                    "vendor-output/** -linguist-vendored",
                    "dir/ linguist-vendored", "\"a name.txt\" linguist-language=Python",
                    "notes.txt linguist-detectable=false", "!*.txt -linguist-detectable"
                });
                File.WriteAllLines(Path.Combine(nestedDirectory, ".gitattributes"), new[]
                {
                    "custom.js !linguist-language", "sample.txt -linguist-detectable linguist-language=C++",
                    "notes.txt !linguist-detectable"
                });

                var root = FolderRules.Load(directory, "", null);
                var nested = FolderRules.Load(nestedDirectory, "src", root);
                Expect(root.IsIgnored("app/debug.log", false));
                Expect(!root.IsIgnored("app/keep.log", false));
                Expect(root.IsIgnored("root-only", false));
                Expect(!root.IsIgnored("app/root-only", false));
                Expect(root.IsIgnored("app/build", true));
                Expect(!root.IsIgnored("app/build", false));
                Expect(root.IsIgnored("build/keep.cs", false));
                Expect(root.IsIgnored("assets/cacheA.c", false));
                Expect(root.IsIgnored("assets/a/b/cache1.h", false));
                Expect(!root.IsIgnored("another/assets/cache1.h", false));
                Expect(!root.IsIgnored("tmp", true));
                Expect(root.IsIgnored("tmp/a/b", false));
                Expect(root.IsIgnored("test4.txt", false));
                Expect(!root.IsIgnored("testx.txt", false));
                Expect(root.IsIgnored("#notes", false));
                Expect(root.IsIgnored("!literal", false));
                Expect(root.IsIgnored("escaped ", false));
                Expect(!root.IsIgnored("escaped", false));
                Expect(root.IsIgnored("trim-this", false));
                Expect(!root.IsIgnored("invalid[", false));
                Expect(!nested.IsIgnored("src/debug.log", false));
                Expect(!nested.IsIgnored("src/a/debug.log", false));
                Expect(nested.IsIgnored("src/private.cs", false));
                Expect(!nested.IsIgnored("src/a/private.cs", false));

                Expect(root.LanguageOverride("a/custom.js") == "TypeScript");
                Expect(root.LanguageOverride("a name.txt") == "Python");
                Expect(nested.LanguageOverride("src/custom.js") == null);
                Expect(nested.LanguageOverride("src/sample.txt") == "C++");
                Expect(root.Detectable("other.txt") == true);
                Expect(root.Detectable("notes.txt") == false);
                Expect(nested.Detectable("src/sample.txt") == false);
                Expect(nested.Detectable("src/notes.txt") == null);
                Expect(root.Excluded("app.js") == true);
                Expect(root.Excluded("custom.js") == false);
                Expect(root.Excluded("dir/source.cs") == null);
                Expect(root.Excluded("third-party/custom.js") == true);
                Expect(root.Excluded("docs/source.cs") == true);
                Expect(!root.Excluded("vendor-output/source.cs", false, true, false));
                Expect(root.Excluded("vendor-output/source.cs", true, true, false));
                Expect(root.Excluded("vendor-output/source.cs", false, true, true));

                var empty = FolderRules.Load(Path.Combine(directory, "empty"), "empty", root);
                Expect(empty.IsIgnored("empty/debug.log", false));
                Expect(empty.Detectable("empty/sample.txt") == true);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static void Expect(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            if (!condition)
                throw new InvalidOperationException("FolderRulesTests assertion failed at line " + line);
        }
    }
}
