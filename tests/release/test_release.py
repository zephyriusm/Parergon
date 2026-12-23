from __future__ import annotations

import hashlib
import importlib.util
import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("parergon_release", ROOT / ".github/scripts/release.py")
release = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(release)
COMMIT = "a" * 40
REPOSITORY = "example/parergon"


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        # Keep fixtures in the ignored build tree for inspection after failures.
        fixture_root = ROOT / "build/release-tests"
        fixture_root.mkdir(parents=True, exist_ok=True)
        self.directory = Path(tempfile.mkdtemp(prefix="assets-", dir=fixture_root))
        self.names = [
            "Parergon-1.2.3-win-x64.zip",
            "Parergon-1.2.3-osx-arm64.dmg",
            "Parergon-1.2.3-osx-x64.dmg",
            "Parergon-1.2.3-linux-x64.deb",
            "Parergon-1.2.3-linux-arm64.deb",
        ]
        for name in self.names:
            path = self.directory / name
            path.write_bytes(b"installer fixture")
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            (self.directory / (name + ".sha256")).write_text(f"{digest}  {name}\n", encoding="utf-8")

    def test_tag_must_be_an_exact_numeric_version(self):
        for tag in ("main", "v01.2.3", "v1.2.3-beta", "v1.2.3\nextra", "--help", "v1.2.3;echo x", "v1\u0662.2.3"):
            with self.subTest(tag=tag), self.assertRaises(release.ReleaseError):
                release.tag_version(tag)

    def test_tag_must_match_the_program_version(self):
        self.assertEqual("1.2.3", release.validate_version("v1.2.3", "project(Parergon VERSION 1.2.3 LANGUAGES C CXX)"))
        for source in ("project(Parergon VERSION 1.2.4 LANGUAGES C CXX)", "project(Parergon VERSION 1.2.3.4)"):
            with self.subTest(source=source), self.assertRaises(release.ReleaseError):
                release.validate_version("v1.2.3", source)

    def test_prepare_resolves_the_tag_commit_and_emits_the_version(self):
        workflows = {"workflowPresets": [{"name": name} for name in (
            "package-win-x64", "package-osx-arm64", "package-osx-x64",
            "package-linux-x64", "package-linux-arm64",
        )]}
        responses = [self.result(COMMIT), self.result("project(Parergon VERSION 1.2.3 LANGUAGES C CXX)"),
                     self.result(json.dumps(workflows)), self.result("release script")]
        output = self.directory / "github-output.txt"
        with patch.object(release, "command", side_effect=responses) as command:
            release.prepare("v1.2.3", output)
        self.assertEqual(f"tag=v1.2.3\ncommit={COMMIT}\nversion=1.2.3\n", output.read_text(encoding="utf-8"))
        self.assertEqual(("git", "rev-parse", "--verify", "refs/tags/v1.2.3^{commit}"), command.call_args_list[0].args)
        self.assertTrue(all(call.args[0] == "git" for call in command.call_args_list))

    def test_complete_platform_assets_are_accepted(self):
        self.assertEqual(10, len(release.validate_assets(self.directory, "1.2.3")))

    def test_missing_platform_is_rejected(self):
        partial = self.directory / "windows-only"
        partial.mkdir()
        for suffix in ("", ".sha256"):
            source = self.directory / (self.names[0] + suffix)
            (partial / source.name).write_bytes(source.read_bytes())
        with self.assertRaisesRegex(release.ReleaseError, "osx-arm64"):
            release.validate_assets(partial, "1.2.3")

    def test_tampered_installer_is_rejected(self):
        (self.directory / self.names[0]).write_bytes(b"modified after checksum generation")
        with self.assertRaisesRegex(release.ReleaseError, "Checksum mismatch"):
            release.validate_assets(self.directory, "1.2.3")

    def test_checksum_cannot_reference_another_file(self):
        checksum = self.directory / (self.names[0] + ".sha256")
        checksum.write_text("a" * 64 + "  ../../other-file\n", encoding="utf-8")
        with self.assertRaisesRegex(release.ReleaseError, "Checksum mismatch"):
            release.validate_assets(self.directory, "1.2.3")

    def test_unexpected_assets_are_rejected(self):
        (self.directory / "unrelated.txt").write_text("not a release artifact", encoding="utf-8")
        with self.assertRaisesRegex(release.ReleaseError, "unexpected"):
            release.validate_assets(self.directory, "1.2.3")

    def test_legacy_signature_suffixes_are_not_release_assets(self):
        for name in ("Parergon-1.2.3-win-x64-setup.exe",
                     "Parergon-1.2.3-win-x64-setup-unsigned.exe",
                     "Parergon-1.2.3-osx-arm64-unsigned.dmg",
                     "Parergon-1.2.3-osx-x64-unnotarized.dmg"):
            with self.subTest(name=name):
                directory = self.directory / Path(name).stem
                directory.mkdir()
                for source in self.directory.iterdir():
                    if source.is_file():
                        (directory / source.name).write_bytes(source.read_bytes())
                (directory / name).write_bytes(b"obsolete installer name")
                with self.assertRaisesRegex(release.ReleaseError, "unexpected"):
                    release.validate_assets(directory, "1.2.3")

    def test_changed_remote_tag_prevents_release_writes(self):
        with patch.object(release, "command", return_value=self.result("b" * 40)) as command:
            with self.assertRaisesRegex(release.ReleaseError, "tag changed"):
                release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertEqual(1, command.call_count)

    def test_public_release_is_never_overwritten(self):
        responses = [self.result(COMMIT), self.result(json.dumps({"isDraft": False, "body": ""}))]
        with patch.object(release, "command", side_effect=responses) as command:
            with self.assertRaisesRegex(release.ReleaseError, "cannot be overwritten"):
                release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertEqual(2, command.call_count)

    def test_unrelated_draft_is_not_overwritten(self):
        responses = [self.result(COMMIT), self.result(json.dumps({"isDraft": True, "body": None}))]
        with patch.object(release, "command", side_effect=responses) as command:
            with self.assertRaisesRegex(release.ReleaseError, "cannot be overwritten"):
                release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertEqual(2, command.call_count)

    def test_network_error_does_not_create_a_release(self):
        responses = [self.result(COMMIT), self.result("", code=1, error="connection timed out")]
        with patch.object(release, "command", side_effect=responses) as command:
            with self.assertRaisesRegex(release.ReleaseError, "Cannot inspect"):
                release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertEqual(2, command.call_count)

    def test_release_notes_follow_release_template_and_list_all_platform_assets(self):
        notes = release.build_release_notes("v1.2.3", COMMIT, REPOSITORY)
        self.assertTrue(notes.startswith("Parergon v1.2.3 正式发布。\n"))
        for heading in ("## 新增功能", "## 优化与修复", "## 下载与说明"):
            self.assertIn(heading, notes)
        self.assertIn("`Parergon-1.2.3-win-x64.zip`（解压即用，支持应用内更新）", notes)
        for rid, _, pattern in release.RELEASE_PLATFORMS:
            expected_name = pattern.format(version="1.2.3", rid=rid)
            self.assertIn(f"`{expected_name}`", notes)
        self.assertIn(f"https://github.com/{REPOSITORY}/compare/<prev-tag>...v1.2.3", notes)
        marker = release.release_marker(COMMIT)
        self.assertIn(marker, notes)
        self.assertGreater(notes.index(marker), notes.index("\n---\n"))

    def test_new_release_stays_a_draft(self):
        complete = {"isDraft": True, "url": "https://example.invalid/draft", "assets": [
            {"name": path.name} for path in self.directory.iterdir()
        ]}
        responses = [self.result(COMMIT), self.result("", code=1, error="release not found"),
                     self.result(""), self.result(json.dumps(complete))]
        with patch.object(release, "command", side_effect=responses) as command:
            self.assertEqual(complete["url"], release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY))
        create_arguments = command.call_args_list[2].args
        self.assertIn("--draft", create_arguments)
        self.assertIn("--verify-tag", create_arguments)
        notes_file = Path(create_arguments[create_arguments.index("--notes-file") + 1])
        self.assertEqual(
            release.build_release_notes("v1.2.3", COMMIT, REPOSITORY),
            notes_file.read_text(encoding="utf-8"),
        )
        self.assertFalse(any("edit" in call.args for call in command.call_args_list))

    def test_retry_can_update_the_same_commit_draft(self):
        complete = {"isDraft": True, "url": "https://example.invalid/draft", "assets": [
            {"name": path.name} for path in self.directory.iterdir()
        ]}
        existing = {"isDraft": True, "body": f"<!-- parergon-release:{COMMIT} -->"}
        responses = [self.result(COMMIT), self.result(json.dumps(existing)),
                     self.result(""), self.result(json.dumps(complete))]
        with patch.object(release, "command", side_effect=responses) as command:
            release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertEqual(("gh", "release", "upload"), command.call_args_list[2].args[:3])
        self.assertFalse(any("edit" in call.args for call in command.call_args_list))

    def test_incomplete_uploaded_assets_fail_without_publishing(self):
        incomplete = {"isDraft": True, "url": "https://example.invalid/draft", "assets": [
            {"name": self.names[0]}
        ]}
        responses = [self.result(COMMIT), self.result("", code=1, error="release not found"),
                     self.result(""), self.result(json.dumps(incomplete))]
        with patch.object(release, "command", side_effect=responses) as command:
            with self.assertRaisesRegex(release.ReleaseError, "exactly the validated"):
                release.create_draft("v1.2.3", COMMIT, self.directory, REPOSITORY)
        self.assertFalse(any("edit" in call.args for call in command.call_args_list))

    @staticmethod
    def result(output, code=0, error=""):
        return subprocess.CompletedProcess([], code, output, error)


if __name__ == "__main__":
    unittest.main()
