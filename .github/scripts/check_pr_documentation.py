import json
import re
import sys
from pathlib import Path, PurePosixPath


TITLE = re.compile(r"^## Spec and architecture impact(?: \(required\))?\s*$", re.I)
SECTION_END = re.compile(r"^#{1,2}\s")
FENCE = re.compile(r"^\s{0,3}(`{3,}|~{3,})(.*)$")
LINK = re.compile(r"\[[^\]\n]+\]\(([^()\s]+)\)")
DOC_PATH = re.compile(r"^docs/(?:specs|adr|architecture)/")
NOT_APPLICABLE = re.compile(r"^[ \t]*(?:[-*] +)?Not applicable:[ \t]*(.+)$", re.I | re.M)


def visible_lines(body):
    fence = None
    for line in re.sub(r"<!--.*?(?:-->|$)", "", body, flags=re.S).splitlines():
        marker = FENCE.match(line)
        if fence:
            if marker and marker[1].startswith(fence) and not marker[2].strip():
                fence = None
        elif marker:
            fence = marker[1]
        else:
            yield line


def check_documentation(body, repository, root):
    lines = list(visible_lines(body))
    headings = [i for i, line in enumerate(lines) if TITLE.fullmatch(line)]
    if len(headings) != 1:
        return ["Add exactly one '## Spec and architecture impact (required)' section."]

    start = headings[0] + 1
    end = next((i for i in range(start, len(lines)) if SECTION_END.match(lines[i])), len(lines))
    section = "\n".join(lines[start:end])
    paths = set()
    for link in LINK.findall(section):
        target = link.split("#", 1)[0]
        if target.startswith("./"):
            target = target[2:]
        blob = re.fullmatch(
            rf"https://github\.com/{re.escape(repository)}/blob/.+?/(docs/.+)", target
        )
        if blob:
            target = blob[1]
        if DOC_PATH.match(target):
            paths.add(target)

    if not paths:
        reason = NOT_APPLICABLE.search(section)
        if reason and reason[1].strip().lower() != "<reason>" and re.search(r"\w", reason[1]):
            return []
        return ["Link applicable spec/ADR/architecture files, or write 'Not applicable: <reason>'."]

    errors = []
    for target in sorted(paths):
        relative = PurePosixPath(target)
        path = root / relative
        if ".." in relative.parts or not path.is_file() or not path.resolve().is_relative_to(root):
            errors.append(f"Documentation path not found in the PR checkout: {target!r}.")
    if not re.search(r"\w", LINK.sub("", section)):
        errors.append("Explain what changed or why the linked documentation remains accurate.")
    return errors


def main():
    if len(sys.argv) != 2:
        print("Usage: check_pr_documentation.py <GitHub pull_request event JSON>", file=sys.stderr)
        return 2
    try:
        event = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
        body = event["pull_request"]["body"] or ""
        repository = event["repository"]["full_name"]
        if not isinstance(body, str) or not isinstance(repository, str):
            raise ValueError("Expected a PR description and repository name.")
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Could not read the pull request event: {error}", file=sys.stderr)
        return 2

    errors = check_documentation(body, repository, Path.cwd())
    for error in errors:
        print(error, file=sys.stderr)
    if errors:
        return 1
    print("Spec and architecture impact statement and local documentation paths passed.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
