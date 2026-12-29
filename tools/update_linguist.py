"""Rebuild the embedded catalog from GitHub Linguist (requires PyYAML)."""

import argparse
import gzip
import io
from pathlib import Path
import re
from urllib.request import urlopen

import yaml


REVISION = "ebda35ed17a8c60935e25f0a9845507b1417e479"
DESTINATION = Path(__file__).resolve().parents[1] / "src" / "Data"


def fetch(revision, file):
    base = f"https://raw.githubusercontent.com/github-linguist/linguist/{revision}/"
    with urlopen(base + file, timeout=30) as response:
        return response.read()


def regex(pattern):
    if isinstance(pattern, list):
        return "|".join(f"(?:{regex(part)})" for part in pattern)
    # Ruby's m flag permits dot to match a newline. .NET uses s for that.
    pattern = re.sub(r"\(\?([ixm-]+)([:)])",
                     lambda match: "(?" + match[1].replace("m", "s") + match[2], pattern)
    # This intersection is used in the Perl POD rule.
    pattern = pattern.replace(r"[\s&&[^\r\n]]", r"[\s-[\r\n]]")
    return pattern.replace("\r", r"\r").replace("\n", r"\n").replace("\t", r"\t")


def conditions(rule, named_patterns):
    if "and" in rule:
        for part in rule["and"]:
            yield from conditions(part, named_patterns)
    elif "pattern" in rule:
        yield ("P", regex(rule["pattern"]))
    elif "negative_pattern" in rule:
        yield ("N", regex(rule["negative_pattern"]))
    elif "named_pattern" in rule:
        yield ("P", named_patterns[rule["named_pattern"]])


def catalog_rows(revision):
    def read_yaml(name):
        return yaml.safe_load(fetch(revision, f"lib/linguist/{name}.yml"))

    def list_field(items):
        if any("\x1f" in item for item in items):
            raise ValueError(f"Unexpected control character in {items}")
        return "\x1f".join(items)

    yield ("#", revision)
    languages = read_yaml("languages")
    popular = set(read_yaml("popular"))
    for name, options in languages.items():
        yield (
            "L", name, options.get("color", ""),
            "1" if options["type"] in ("programming", "markup") else "0",
            "1" if name in popular else "0",
            options.get("group", ""),
            list_field(options.get("aliases", [])),
            list_field(options.get("extensions", [])),
            list_field(options.get("filenames", [])),
            list_field(options.get("interpreters", [])),
        )

    generic = read_yaml("generic")["extensions"]
    yield ("G", list_field(generic))
    heuristics = read_yaml("heuristics")
    named_patterns = {key: regex(part) for key, part in heuristics["named_patterns"].items()}
    for group in heuristics["disambiguations"]:
        yield ("E", list_field(group["extensions"]))
        for rule in group["rules"]:
            names = rule["language"]
            if isinstance(names, str):
                names = [names]
            if any(name not in languages for name in names):
                raise ValueError(f"Heuristic references a missing language: {names}")
            yield ("R", list_field(names))
            yield from conditions(rule, named_patterns)

    for file, kind in (("vendor", "V"), ("documentation", "D")):
        for path_pattern in read_yaml(file):
            yield (kind, regex(path_pattern))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--revision", default=REVISION, help="GitHub Linguist commit SHA")
    args = parser.parse_args()
    if not re.fullmatch(r"[a-fA-F0-9]{40}", args.revision):
        parser.error("--revision must be a full Git commit SHA")

    raw = io.BytesIO()
    with gzip.GzipFile(filename="", fileobj=raw, mode="wb", mtime=0) as compressed:
        for row in catalog_rows(args.revision):
            if any(any(ch in field for ch in "\t\r\n") for field in row):
                raise ValueError(f"Unexpected control character in row: {row}")
            compressed.write(("\t".join(row) + "\n").encode("utf-8"))
    license_text = fetch(args.revision, "LICENSE")
    DESTINATION.mkdir(parents=True, exist_ok=True)
    (DESTINATION / "LanguageCatalog.gz").write_bytes(raw.getvalue())
    (DESTINATION / "License.txt").write_bytes(license_text)


if __name__ == "__main__":
    main()
