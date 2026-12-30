#!/usr/bin/env python3
"""Regenerate llms-full.txt from the repository docs that llms.txt links to.

llms.txt is the curated index. llms-full.txt concatenates every relative repository
path that index links to, in first-appearance order, so a tool can fetch the corpus
in one file. External URLs, llms.txt itself, and llms-full.txt are not inlined.

Run from the repository root:

    python3 tools/generate-llms-full.py

The output is deterministic: UTF-8, LF newlines, first-appearance link order, and
each source file's current text with a trailing newline. DocumentationConsistencyTests
fails when the committed corpus drifts from those sources.
"""
from __future__ import annotations

import argparse
import pathlib
import re
import sys

LINK_RE = re.compile(r"\]\(([^)#]+)(?:#[^)]+)?\)")
SKIP = {"llms.txt", "llms-full.txt"}
HEADER = """# pengdows.crud — Full Reference (llms-full.txt)

> This is the full-content companion to [`llms.txt`](llms.txt), per the
> llmstxt.org convention: every repository doc `llms.txt` links to, concatenated
> in full so a tool or LLM that wants the complete corpus in one fetch doesn't
> have to follow links individually. `llms.txt` stays the concise index; this
> file is the payload. External URLs, `llms.txt` itself, and this file are not
> inlined.

"""


def repository_root() -> pathlib.Path:
    here = pathlib.Path(__file__).resolve()
    for candidate in [here.parent, *here.parents]:
        if (candidate / "llms.txt").is_file() and (candidate / "pengdows.crud.sln").is_file():
            return candidate
    raise SystemExit("Could not locate the repository root.")


def linked_sources(index_text: str) -> list[str]:
    links: list[str] = []
    for match in LINK_RE.finditer(index_text):
        link = match.group(1)
        if link.startswith("http://") or link.startswith("https://"):
            continue
        if link in SKIP:
            continue
        if link not in links:
            links.append(link)
    return links


def render(root: pathlib.Path) -> str:
    index_text = (root / "llms.txt").read_text(encoding="utf-8")
    parts = [HEADER]
    missing: list[str] = []
    for link in linked_sources(index_text):
        path = root / link
        if not path.is_file():
            missing.append(link)
            continue
        body = path.read_text(encoding="utf-8").replace("\r\n", "\n")
        if not body.endswith("\n"):
            body += "\n"
        parts.append("---\n\n")
        parts.append(f"## Source: `{link}`\n")
        parts.append(body)
    if missing:
        raise SystemExit("llms.txt links to missing files:\n  " + "\n  ".join(missing))
    return "".join(parts)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--check",
        action="store_true",
        help="exit 1 if llms-full.txt differs from the generated corpus",
    )
    args = parser.parse_args()
    root = repository_root()
    generated = render(root)
    target = root / "llms-full.txt"
    if args.check:
        current = target.read_text(encoding="utf-8") if target.is_file() else ""
        if current != generated:
            print("llms-full.txt is stale. Run: python3 tools/generate-llms-full.py", file=sys.stderr)
            return 1
        return 0
    target.write_text(generated, encoding="utf-8", newline="\n")
    print(f"wrote {target.relative_to(root)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
