#!/usr/bin/env python3
"""Check repository file policy and approved fixture hashes; never print sensitive matches.

Default scans the prospective Git commit (index + non-ignored untracked files).
--all-files checks a clean source snapshot before packaging (includes ignored files).
This is a guardrail, not a guarantee of anonymisation or a full secret scan.
"""
import argparse
import hashlib
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = "samples/SHA256SUMS"
SCREENSHOT_MANIFEST = "docs/screenshots/SHA256SUMS"
APPROVED_PDFS = frozenset("samples/" + name for name in (
    "activobank-combined-demo.pdf", "activobank-demo.pdf",
    "finlab-activobank-demo.pdf", "finlab-invoice-demo.pdf",
    "finlab-revolut-demo.pdf", "invoice-demo.pdf", "mixed-demo.pdf",
    "novo-banco-demo.pdf", "novo-banco-format-demo.pdf",
    "novo-banco-integrated-demo.pdf", "novo-banco-transfers-demo.pdf",
    "ocr-recovery-demo.pdf", "revolut-demo.pdf", "scan-demo.pdf",
))
APPROVED_SCREENSHOTS = frozenset("docs/screenshots/" + name + ".webp" for name in (
    "overview", "transfer-suggestions", "transfer-confirmed",
    "category-review", "invoice-matching", "pdf-inspector",
))
APPROVED_BINARY = APPROVED_PDFS | APPROVED_SCREENSHOTS
BLOCKED_DIRS = {"data", "backups", "inbox", "private", "proper", "reports", "exports",
                "bin", "obj", "node_modules", "wwwroot", ".vs", ".idea", "testresults",
                "__pycache__", ".pytest_cache"}
BLOCKED_EXTENSIONS = {".db", ".sqlite", ".sqlite3", ".csv", ".xlsx", ".xls",
                      ".ofx", ".qif", ".zip", ".log", ".pfx", ".p12", ".pem", ".key"}
TEXT_EXTENSIONS = {".cs", ".csproj", ".props", ".sln", ".md", ".py", ".json", ".yml",
                   ".yaml", ".tsx", ".ts", ".css", ".html", ".cjs", ".txt", ".ps1"}
TEXT_NAMES = {".gitignore", ".gitattributes", "SHA256SUMS", "LICENSE"}
SECRET_PATTERNS = [
    re.compile(rb"-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----"),
    re.compile(rb"\b(?:ghp_|gho_|ghu_|ghs_|github_pat_)[a-zA-Z0-9_]{20,}\b"),
    re.compile(rb"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b"),
    re.compile(rb"\bPT50(?:[ ]?\d){21}\b"),
]
MAX_FILE_BYTES = 2 * 1024 * 1024

def git(*args):
    return subprocess.check_output(["git", "-C", str(ROOT), *args], stderr=subprocess.PIPE)

def file_inventory(all_files):
    if all_files:
        return {p.relative_to(ROOT).as_posix(): False for p in ROOT.rglob("*")
                if (p.is_file() or p.is_symlink()) and ".git" not in p.relative_to(ROOT).parts}
    if Path(git("rev-parse", "--show-toplevel").decode().strip()).resolve() != ROOT:
        raise ValueError("Git repository root does not match the FinLab source root")
    tracked = git("ls-files", "-z", "--cached").decode("utf-8").split("\0")
    untracked = git("ls-files", "-z", "--others", "--exclude-standard").decode("utf-8").split("\0")
    return {**{p: False for p in untracked if p}, **{p: True for p in tracked if p}}

def read_file(path, indexed):
    local = ROOT / path
    if local.is_symlink():
        raise ValueError("symbolic links are not allowed")
    if indexed:
        entry = git("ls-files", "-s", "--", path)
        if not entry.startswith((b"100644 ", b"100755 ")):
            raise ValueError("not a regular staged file")
        return git("show", ":" + path)
    if local.stat().st_size > MAX_FILE_BYTES:
        raise ValueError("size exceeds policy")
    return local.read_bytes()

def policy_reason(path):
    p = PurePosixPath(path)
    name = p.name.lower()
    if any(part.lower() in BLOCKED_DIRS or part.lower().startswith((".review-test-", ".category-test-", ".catalog-test-"))
           for part in p.parts[:-1]):
        return "private or generated directory"
    if (p.suffix.lower() in BLOCKED_EXTENSIONS or ".db-" in name or ".sqlite-" in name
        or ".sqlite3-" in name or name.startswith((".env", "finlab-layout", "finlab-private"))
        or ("private" in name and p.suffix.lower() == ".json")):
        return "private, secret or generated file type"
    if p.suffix.lower() == ".pdf":
        return None if path in APPROVED_PDFS else "PDF is not an approved fictional fixture"
    if p.suffix.lower() in {".webp", ".png", ".jpg", ".jpeg"}:
        return None if path in APPROVED_SCREENSHOTS else "image is not an approved fictional demo screenshot"
    if p.suffix.lower() not in TEXT_EXTENSIONS and p.name not in TEXT_NAMES:
        return "unapproved file type (review before extending policy)"
    return None

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--all-files", action="store_true")
    args = parser.parse_args()
    errors = []
    try:
        files = file_inventory(args.all_files)
        manifest = {}
        for name, approved in ((MANIFEST, APPROVED_PDFS),
                               (SCREENSHOT_MANIFEST, APPROVED_SCREENSHOTS)):
            current = {}
            for line in read_file(name, files[name]).decode("ascii").splitlines():
                digest, path = line.split("  ", 1)
                if path in current or not re.fullmatch(r"[a-f0-9]{64}", digest):
                    raise ValueError("invalid or duplicate manifest entry")
                current[path] = digest
            if set(current) != approved:
                raise ValueError("manifest must match the explicit asset allowlist")
            manifest.update(current)
    except (OSError, KeyError, ValueError, subprocess.SubprocessError):
        print("Hygiene check could not read inventory or fixture manifest. Use --all-files for a clean non-Git source tree.", file=sys.stderr)
        return 1
    for missing in sorted(APPROVED_BINARY - files.keys()):
        errors.append((missing, "approved fixture missing" if missing in APPROVED_PDFS else "approved screenshot missing"))
    for path, indexed in sorted(files.items()):
        reason = policy_reason(path)
        if reason:
            errors.append((path, reason))
            continue
        try:
            content = read_file(path, indexed)
            if len(content) > MAX_FILE_BYTES:
                errors.append((path, "size exceeds policy"))
            elif path in APPROVED_PDFS:
                if not content.startswith(b"%PDF-") or hashlib.sha256(content).hexdigest() != manifest[path]:
                    errors.append((path, "fixture bytes changed; regenerate and review"))
            elif path in APPROVED_SCREENSHOTS:
                if not (content.startswith(b"RIFF") and content[8:12] == b"WEBP") or hashlib.sha256(content).hexdigest() != manifest[path]:
                    errors.append((path, "screenshot bytes changed; review before updating manifest"))
            else:
                if b"\0" in content:
                    errors.append((path, "unexpected binary content"))
                elif any(pattern.search(content) for pattern in SECRET_PATTERNS):
                    errors.append((path, "potential sensitive token or identifier"))
        except (OSError, ValueError, subprocess.SubprocessError):
            errors.append((path, "could not verify regular file"))
    for path, message in errors:
        print(f"FAIL {path}: {message}", file=sys.stderr)
    print(f"Hygiene: {len(files)} files checked; {len(APPROVED_PDFS)} approved PDFs; {len(APPROVED_SCREENSHOTS)} approved screenshots; {len(errors)} findings.")
    return int(bool(errors))

if __name__ == "__main__":
    sys.exit(main())
