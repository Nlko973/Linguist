# Linguist

[Русский README](README.ru.md)

Linguist is a small Windows app that shows how much of a project is written in each language. Open a folder or drop it onto the window. Analysis works offline and needs no Git repository or account. The interface is in Russian.

<p><img src="docs/preview.png" width="800" alt="Example project with Ruby, C, Go, Lex, Shell, Dockerfile and Rust in a color-coded chart"></p>

- See each language’s share of the source bytes, file count and size. Hover over a language to highlight its segment.
- Press **Ctrl+O** to open a folder, **F5** to rescan, **Esc** to cancel or **Ctrl+C** to copy the results.
- You can also drop a folder onto `Linguist.exe` or run `Linguist.exe "C:\Projects\Atlas"`.

The [single-language view](docs/single.png) uses a compact full-width row. Projects with five or more languages use two columns.

## Project card and privacy

The [About dialog](docs/project.png) shows the author, a clickable repository link and the latest available description, avatar and counters for **Nlko973/Linguist**. It starts with a bundled snapshot. Opening the dialog triggers an anonymous HTTPS request to GitHub for this app’s own public metadata and avatar. A successful update is reused for ten minutes. If GitHub is unreachable, the card keeps its local data.

Scanning a folder makes no network requests. Paths, filenames and file contents stay on your computer.

## How it works

The app uses the [GitHub Linguist catalog and detection rules](https://github.com/github-linguist/linguist/tree/ebda35ed17a8c60935e25f0a9845507b1417e479/lib/linguist) for 869 languages. It checks filenames, extensions, interpreter directives, editor modelines and a sample of up to 16 KiB per file. Each percentage uses the **full byte size** of the matching files. The chart groups related languages and uses Linguist colors.

By default, the scanner counts programming and markup languages. It skips binary files, links, common dependency and build directories, documentation and recognized generated files. Local `.gitignore` rules and the `linguist-language`, `linguist-detectable`, `linguist-generated`, `linguist-vendored` and `linguist-documentation` attributes in `.gitattributes` can refine the results.

The app scans the working folder, including untracked files. It does not read the Git index, global Git settings or attribute macros. Generated-file checks are a subset of upstream rules. Ambiguous files use heuristics and common defaults without the upstream Bayesian classifier. Results can differ from GitHub.

## Build and verification

Use Windows with the .NET 10 SDK and the .NET Framework 4.8 targeting pack.

```powershell
dotnet build Linguist.slnx -c Release
.\tests\bin\Release\net48\Linguist.Tests.exe
```

Copy **`dist\Linguist.exe`** to any folder. Only .NET Framework 4.8 or later is required at runtime. The catalog, icons and license notices are embedded in the executable.

Tests run offline by default. Set `$env:LINGUIST_TEST_ONLINE = '1'` before running them to also verify that live GitHub data reaches the About dialog.

The generated assets are checked in. To refresh them, install Python 3.11 with PyYAML, Pillow 11.3.0 and resvg-py 0.6.0, then run `python tools/update_linguist.py` and `python tools/update_icons.py`.

## Attribution

Author [Niko](https://github.com/Nlko973). [Issues](https://github.com/Nlko973/Linguist/issues).

This project is independent of GitHub. [GitHub Linguist](https://github.com/github-linguist/linguist) provides the language data and rules ([MIT license](src/Data/License.txt)). [Material Icon Theme](https://github.com/material-extensions/vscode-material-icon-theme) provides icons for 200 catalog entries ([MIT license](src/Data/Icons.License.txt)). The app draws letter badges for the remaining entries.
