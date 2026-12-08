#!/usr/bin/env python3
"""Builds the content of the public showcase repository (releases, documentation, issue tracking).

  python3 scripts/build_showcase.py OUT_DIR owner/showcase-repo

The product source stays in a private repository. The showcase gets README.md, README.fr.md, LICENSE, SECURITY.md,
CHANGELOG.md and the wiki screenshots, with links to unpublished files pointed at the showcase's wiki.
Everything in OUT_DIR except .git and .github is replaced.
"""
import re
import shutil
import sys
from pathlib import Path

root = Path(__file__).resolve().parent.parent
out = Path(sys.argv[1])
repo = sys.argv[2]
wiki = f"https://github.com/{repo}/wiki"

out.mkdir(parents=True, exist_ok=True)
for p in out.iterdir():
    if p.name in (".git", ".github"):
        continue
    shutil.rmtree(p) if p.is_dir() else p.unlink()

for name in ("LICENSE", "SECURITY.md", "CHANGELOG.md"):
    shutil.copy(root / name, out / name)
(out / "docs" / "wiki").mkdir(parents=True)
shutil.copytree(root / "docs" / "wiki" / "images", out / "docs" / "wiki" / "images")
shutil.copytree(root / "docs" / "images", out / "docs" / "images")

banners = {
    "README.md": "> This repository hosts the releases, the documentation ([wiki](" + wiki + ")) and the issue tracker of RungVault. "
                 "The source code is maintained in a private repository.\n\n",
    "README.fr.md": "> Ce dépôt héberge les versions, la documentation ([wiki](" + wiki + ")) et le suivi des problèmes de RungVault. "
                    "Le code source est maintenu dans un dépôt privé.\n\n",
}
for name, banner in banners.items():
    text = (root / name).read_text(encoding="utf-8")
    text = text.replace("](docs/wiki/Home.md)", f"]({wiki})")
    # The install script and the releases live in the showcase repository when there is one.
    text = text.replace("github.com/Installation-04/RungVault/releases", f"github.com/{repo}/releases")
    text = re.sub(r"\[([^\]]*)\]\(docs/phase-1-design\.md\)", r"\1", text)
    text = re.sub(r"\s*(Design|Conception)\s*:\s*`docs/phase-1-design\.md`\.?", "", text)
    (out / name).write_text(banner + text, encoding="utf-8")
print("showcase built")
