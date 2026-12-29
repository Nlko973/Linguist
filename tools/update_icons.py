"""Rebuild the embedded language logos from Material Icon Theme.

Build-time tools: python -m pip install Pillow==11.3.0 resvg-py==0.6.0
"""

import argparse
import gzip
import hashlib
import io
import json
from pathlib import Path
import re
import tarfile
from urllib.request import urlopen

from PIL import Image
import resvg_py


VERSION = "5.41.0"
ARCHIVE_SHA256 = "4cea1bd14637a465c01c1dcc11ffdf2b953de73e30d5e3215c3e828e0218bf6f"
ARCHIVE_URL = (
    "https://registry.npmjs.org/material-icon-theme/-/"
    f"material-icon-theme-{VERSION}.tgz"
)
DATA = Path(__file__).resolve().parents[1] / "src" / "Data"
COLUMNS = 12
CELL_SIZE = 40
ICON_SIZE = 36

# Material Icon Theme uses editor language IDs or filename extensions for these names.
ALIASES = {
    "ABAP CDS": "cds",
    "Apex": "salesforce",
    "Awk": "console",
    "Batchfile": "console",
    "BibTeX": "bibliography",
    "C#": "csharp",
    "C++": "cpp",
    "CSV": "table",
    "CoffeeScript": "coffee",
    "Common Lisp": "lisp",
    "Dockerfile": "docker",
    "F#": "fsharp",
    "Fish": "console",
    "Fortran Free Form": "fortran",
    "GDScript": "godot",
    "GLSL": "shader",
    "Godot Resource": "godot-assets",
    "HLSL": "shader",
    "HTML+Razor": "razor",
    "JSON with Comments": "json",
    "Jupyter Notebook": "jupyter",
    "Nushell": "console",
    "Objective-C++": "objective-cpp",
    "PLSQL": "database",
    "PLpgSQL": "database",
    "Protocol Buffer": "proto",
    "Q#": "qsharp",
    "RobotFramework": "robot",
    "SCSS": "sass",
    "SQL": "database",
    "ShaderLab": "shader",
    "Shell": "console",
    "Standard ML": "sml",
    "TSV": "table",
    "Unix Assembly": "assembly",
    "V": "vlang",
    "Vim script": "vim",
    "Vim9 Script": "vim",
    "Visual Basic .NET": "visualstudio",
    "WGSL": "shader",
    "XQuery": "xml",
    "XSLT": "xml",
}


def canonical(name):
    return re.sub(r"[\s_-]+", "", name.casefold())


def language_names():
    with gzip.open(DATA / "LanguageCatalog.gz", "rt", encoding="utf-8") as catalog:
        return [line.split("\t", 2)[1] for line in catalog if line.startswith("L\t")]


def select_icons(archive, manifest):
    assets = {
        Path(name).stem
        for name in archive.getnames()
        if re.fullmatch(r"package/icons/[^/]+\.svg", name)
        and not Path(name).stem.startswith("folder-")
    }
    direct = {canonical(name): name for name in sorted(assets)}
    if not set(ALIASES.values()) <= assets:
        raise ValueError(f"Unknown icon IDs: {sorted(set(ALIASES.values()) - assets)}")

    light_ids = {}
    for kind in ("fileExtensions", "fileNames", "languageIds"):
        for key, light in manifest["light"].get(kind, {}).items():
            normal = manifest[kind].get(key)
            if normal and light == f"{normal}_light":
                light_ids[normal] = light

    selected = {}
    for name in language_names():
        icon = ALIASES.get(name) or direct.get(canonical(name))
        if icon:
            selected[name] = light_ids.get(icon, icon)
    return selected


def build(archive_bytes):
    if hashlib.sha256(archive_bytes).hexdigest() != ARCHIVE_SHA256:
        raise ValueError(f"Unexpected checksum for Material Icon Theme {VERSION}")

    with tarfile.open(fileobj=io.BytesIO(archive_bytes), mode="r:gz") as archive:
        manifest = json.load(archive.extractfile("package/dist/material-icons.json"))
        icons = select_icons(archive, manifest)
        rows = (len(icons) + COLUMNS - 1) // COLUMNS
        atlas = Image.new("RGBA", (COLUMNS * CELL_SIZE, rows * CELL_SIZE))
        thumbnails = {}
        for index, (language, icon) in enumerate(icons.items()):
            if icon not in thumbnails:
                svg = archive.extractfile(f"package/icons/{icon}.svg").read().decode("utf-8")
                png = resvg_py.svg_to_bytes(
                    svg_string=svg, width=ICON_SIZE, height=ICON_SIZE, skip_system_fonts=True
                )
                with Image.open(io.BytesIO(png)) as image:
                    thumbnail = image.convert("RGBA")
                if thumbnail.getbbox() is None:
                    raise ValueError(f"Icon {icon} for {language} rendered empty")
                thumbnails[icon] = thumbnail
            x = index % COLUMNS * CELL_SIZE + (CELL_SIZE - ICON_SIZE) // 2
            y = index // COLUMNS * CELL_SIZE + (CELL_SIZE - ICON_SIZE) // 2
            atlas.paste(thumbnails[icon], (x, y))

        atlas.save(DATA / "Icons.png", optimize=True)
        (DATA / "Icons.txt").write_bytes(("".join(f"{name}\n" for name in icons)).encode("utf-8"))
        (DATA / "Icons.License.txt").write_bytes(archive.extractfile("package/LICENSE").read())
    print(f"{len(icons)} language icons from Material Icon Theme {VERSION}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, help="Local copy of the pinned npm archive")
    args = parser.parse_args()
    if args.archive:
        build(args.archive.read_bytes())
    else:
        with urlopen(ARCHIVE_URL, timeout=30) as response:
            build(response.read())


if __name__ == "__main__":
    main()
