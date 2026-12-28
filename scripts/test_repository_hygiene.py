"""Regression tests for the publication guard, using only fictional files."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]

class RepositoryHygieneTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / "scripts").mkdir()
        shutil.copy(ROOT / "scripts/check_repository_hygiene.py", self.root / "scripts")
        shutil.copytree(ROOT / "samples", self.root / "samples")
        (self.root / "docs").mkdir()
        shutil.copytree(ROOT / "docs/screenshots", self.root / "docs/screenshots")
        shutil.copy(ROOT / ".gitignore", self.root / ".gitignore")

    def guard(self, *args):
        return subprocess.run([sys.executable, "scripts/check_repository_hygiene.py", *args],
            cwd=self.root, capture_output=True, text=True)

    def git(self, *args):
        subprocess.run(["git", *args], cwd=self.root, check=True, capture_output=True)

    def test_clean_snapshot_passes(self):
        self.assertEqual(self.guard("--all-files").returncode, 0)

    def test_extra_pdf_fails(self):
        (self.root / "samples/private-statement.pdf").write_bytes(b"Fictional placeholder")
        result = self.guard("--all-files")
        self.assertEqual(result.returncode, 1)
        self.assertIn("not an approved fictional fixture", result.stderr)

    def test_changed_approved_screenshot_fails(self):
        with (self.root / "docs/screenshots/overview.webp").open("ab") as f:
            f.write(b"changed")
        self.assertIn("screenshot bytes changed", self.guard("--all-files").stderr)

    def test_force_staged_extra_screenshot_fails(self):
        self.git("init", "--quiet")
        self.git("add", ".")
        (self.root / "docs/screenshots/unapproved.webp").write_bytes(b"Fictional placeholder")
        self.git("add", "-f", "docs/screenshots/unapproved.webp")
        self.assertIn("image is not an approved fictional demo screenshot", self.guard().stderr)

    def test_private_db_fails(self):
        (self.root / "Data").mkdir()
        (self.root / "Data/test.db").write_bytes(b"Fictional database placeholder")
        result = self.guard("--all-files")
        self.assertEqual(result.returncode, 1)
        self.assertIn("private or generated directory", result.stderr)

    def test_changed_approved_pdf_fails(self):
        with (self.root / "samples/revolut-demo.pdf").open("ab") as f:
            f.write(b"changed")
        self.assertIn("fixture bytes changed", self.guard("--all-files").stderr)

    def test_missing_fixture_fails(self):
        (self.root / "samples/revolut-demo.pdf").unlink()
        self.assertIn("approved fixture missing", self.guard("--all-files").stderr)

    def test_force_staged_private_pdf_fails(self):
        self.git("init", "--quiet")
        self.git("add", ".")
        self.assertEqual(self.guard().returncode, 0)
        (self.root / "samples/unapproved.pdf").write_bytes(b"Fictional placeholder")
        self.git("add", "-f", "samples/unapproved.pdf")
        self.assertIn("not an approved fictional fixture", self.guard().stderr)

    def test_index_bytes_are_checked_not_working_copy(self):
        self.git("init", "--quiet")
        self.git("add", ".")
        fixture = self.root / "samples/revolut-demo.pdf"
        original = fixture.read_bytes()
        fixture.write_bytes(original + b"staged change")
        self.git("add", "samples/revolut-demo.pdf")
        fixture.write_bytes(original)
        self.assertIn("fixture bytes changed", self.guard().stderr)

    def test_token_match_does_not_echo_value(self):
        token = b"gh" + b"p_" + b"A" * 36
        (self.root / "README.md").write_bytes(token)
        result = self.guard("--all-files")
        self.assertEqual(result.returncode, 1)
        self.assertIn("potential sensitive token", result.stderr)
        self.assertNotIn(token.decode("ascii"), result.stderr)

if __name__ == "__main__":
    unittest.main()
