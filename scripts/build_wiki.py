#!/usr/bin/env python3
"""Turns docs/wiki into the layout GitHub's wiki expects, in the folder given as argument.

  python3 scripts/build_wiki.py OUT_DIR [owner/repo]

With RV_SHOWCASE=1 the target is the public showcase repository (the source lives in a private one): links to files
that the showcase does not publish (see scripts/build_showcase.py) are reduced to their text.

- links between pages lose their .md (GitHub wiki pages are addressed by name);
- links to files outside docs/wiki become absolute links to the repository;
- _Sidebar.md is generated from the table in Home.md;
- images are copied next to the pages.
Everything previously in OUT_DIR except .git is removed first, so deleted pages disappear from the wiki.
"""
import os
import re
import shutil
import sys
from pathlib import Path

src = Path(__file__).resolve().parent.parent / "docs" / "wiki"
out = Path(sys.argv[1])
repo = sys.argv[2] if len(sys.argv) > 2 else "Installation-04/RungVault"
blob = f"https://github.com/{repo}/blob/main/"

out.mkdir(parents=True, exist_ok=True)
for p in out.iterdir():
    if p.name == ".git":
        continue
    shutil.rmtree(p) if p.is_dir() else p.unlink()
shutil.copytree(src / "images", out / "images")

SHOWCASE = os.environ.get("RV_SHOWCASE") == "1"
PUBLISHED = {"README.md", "README.fr.md", "LICENSE", "SECURITY.md", "CHANGELOG.md"}
link = re.compile(r"(\[[^\]]*\])\(([^)\s]+)\)")


def fix(m: re.Match) -> str:
    label, target = m.group(1), m.group(2)
    if re.match(r"^(https?:|mailto:|#)", target) or target.startswith("images/"):
        return m.group(0)
    path, _, frag = target.partition("#")
    frag = f"#{frag}" if frag else ""
    if "/" not in path and path.endswith(".md"):
        return f"{label}({path[:-3]}{frag})"
    # A path outside docs/wiki, relative to it (../../README.fr.md, ../phase-1-design.md).
    resolved = (src / path).resolve()
    root = src.parent.parent
    try:
        rel = resolved.relative_to(root).as_posix()
        if SHOWCASE and rel not in PUBLISHED:
            return label[1:-1]
        return f"{label}({blob}{rel}{frag})"
    except ValueError:
        return m.group(0)


pages = []
for md in sorted(src.glob("*.md")):
    text = link.sub(fix, md.read_text(encoding="utf-8"))
    (out / md.name).write_text(text, encoding="utf-8")
    pages.append(md.stem)

home = (src / "Home.md").read_text(encoding="utf-8")
rows = re.findall(r"^\| \[([^\]]+)\]\(([A-Za-z0-9_-]+)\.md\)", home, re.M)
side = ["**[RungVault](Home)**", ""] + [f"- [{title}]({page})" for title, page in rows]
side += ["", f"[Repository](https://github.com/{repo})"]
(out / "_Sidebar.md").write_text("\n".join(side) + "\n", encoding="utf-8")

missing = [p for _, p in rows if p not in pages]
if missing:
    sys.exit(f"Home.md links to pages that do not exist: {missing}")
print(f"{len(pages)} pages, {len(list((out / 'images').iterdir()))} images")
