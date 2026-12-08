"""Validate versioned installer assets and upload them to a GitHub Release draft."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
from pathlib import Path


class ReleaseError(ValueError):
    pass


# 统一声明受支持的发布平台、CMake 打包预设和安装包命名模板。
RELEASE_PLATFORMS: tuple[tuple[str, str, str], ...] = (
    ("win-x64", "package-win-x64", "Parergon-{version}-{rid}.zip"),
    ("osx-arm64", "package-osx-arm64", "Parergon-{version}-{rid}.dmg"),
    ("osx-x64", "package-osx-x64", "Parergon-{version}-{rid}.dmg"),
    ("linux-x64", "package-linux-x64", "Parergon-{version}-{rid}.deb"),
    ("linux-arm64", "package-linux-arm64", "Parergon-{version}-{rid}.deb"),
)


def tag_version(tag: str) -> str:
    if not re.fullmatch(r"v(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)", tag):
        raise ReleaseError("Use an existing version tag in the form vMAJOR.MINOR.PATCH.")
    return tag[1:]


def validate_version(tag: str, cmake_source: str) -> str:
    version = tag_version(tag)
    match = re.search(
        r"^\s*project\s*\(\s*Parergon\s+VERSION\s+([0-9]+\.[0-9]+\.[0-9]+)(?=\s|\))",
        cmake_source,
        flags=re.MULTILINE | re.IGNORECASE,
    )
    if not match or match.group(1) != version:
        raise ReleaseError(f"Tag {tag} must match the root CMake project version.")
    return version


def command(*arguments: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    result = subprocess.run(arguments, capture_output=True, text=True, encoding="utf-8", check=False)
    if check and result.returncode:
        raise ReleaseError(f"{arguments[0]} failed: {result.stderr.strip()}")
    return result


def prepare(tag: str, output: Path) -> None:
    tag_version(tag)
    commit = command("git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}").stdout.strip()
    cmake_source = command("git", "show", f"{commit}:CMakeLists.txt").stdout
    version = validate_version(tag, cmake_source)
    presets = json.loads(command("git", "show", f"{commit}:CMakePresets.json").stdout)
    available = {preset["name"] for preset in presets.get("workflowPresets", [])}
    required = {preset for _, preset, _ in RELEASE_PLATFORMS}
    if not required.issubset(available):
        raise ReleaseError("The selected tag must include all platform packaging workflows.")
    command("git", "show", f"{commit}:.github/scripts/release.py")
    with output.open("a", encoding="utf-8", newline="\n") as stream:
        stream.write(f"tag={tag}\ncommit={commit}\nversion={version}\n")
    print(f"Prepared {tag} from commit {commit}.")


def validate_assets(directory: Path, version: str) -> list[Path]:
    assets = []
    for rid, _, pattern in RELEASE_PLATFORMS:
        installer = directory / pattern.format(version=version, rid=rid)
        if not installer.is_file():
            raise ReleaseError(f"Missing {rid} installer for version {version}: {installer.name}.")
        checksum = installer.with_name(installer.name + ".sha256")
        if not checksum.is_file():
            raise ReleaseError(f"Missing checksum for {installer.name}.")
        parts = checksum.read_text(encoding="utf-8").split()
        digest = hashlib.sha256()
        with installer.open("rb") as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(chunk)
        if len(parts) != 2 or parts[1] != installer.name or parts[0].lower() != digest.hexdigest():
            raise ReleaseError(f"Checksum mismatch for {installer.name}.")
        assets.extend((installer, checksum))
    if {path.name for path in directory.iterdir()} != {path.name for path in assets}:
        raise ReleaseError("The asset directory contains unexpected files or versions.")
    return assets


def create_draft(tag: str, commit: str, directory: Path, repository: str) -> str:
    version = tag_version(tag)
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        raise ReleaseError("A full Git commit SHA is required.")
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository):
        raise ReleaseError("GITHUB_REPOSITORY must contain owner/repository.")
    assets = validate_assets(directory, version)
    remote_commit = command("gh", "api", f"repos/{repository}/commits/{tag}", "--jq", ".sha").stdout.strip()
    if remote_commit != commit:
        raise ReleaseError("The remote version tag changed during the build; no Release was modified.")
    marker = f"<!-- parergon-release:{commit} -->"
    existing = command("gh", "release", "view", tag, "--repo", repository,
                       "--json", "isDraft,body,url", check=False)
    if existing.returncode == 0:
        release = json.loads(existing.stdout)
        if not release.get("isDraft") or marker not in (release.get("body") or ""):
            raise ReleaseError("This Release already exists and cannot be overwritten by this workflow.")
        command("gh", "release", "upload", tag, *map(str, assets), "--repo", repository, "--clobber")
    else:
        if "not found" not in existing.stderr.lower():
            raise ReleaseError(f"Cannot inspect the existing Release: {existing.stderr.strip()}")
        notes = directory.parent / "release-notes.md"
        notes.write_text(
            f"{marker}\n"
            f"从版本标签 `{tag}`、提交 `{commit}` 自动构建。\n\n"
            "附件包含 Windows x64 绿色便携压缩包（.zip）、Apple Silicon Mac、Intel Mac（.dmg）及 Linux x64/arm64（.deb）安装包和 SHA-256 校验文件。\n\n"
            "完整功能与安装流程需验收。\n\n"
            "验收后可在 GitHub 手动公开此草稿，并按实际状态选择是否标记为预发布版本。\n"
            "对应源码可从本 Release 的 Source code 附件获取。\n",
            encoding="utf-8",
        )
        command("gh", "release", "create", tag, *map(str, assets), "--repo", repository,
                "--verify-tag", "--draft", "--title", f"Parergon {tag}", "--notes-file", str(notes))
    completed = json.loads(command("gh", "release", "view", tag, "--repo", repository,
                                   "--json", "isDraft,assets,url").stdout)
    uploaded = {asset["name"] for asset in completed["assets"]}
    if not completed["isDraft"] or uploaded != {path.name for path in assets}:
        raise ReleaseError("The Release draft does not contain exactly the validated installer assets.")
    print(f"Release draft: {completed['url']}")
    return completed["url"]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="operation", required=True)
    prepare_parser = subparsers.add_parser("prepare")
    prepare_parser.add_argument("--tag", required=True)
    prepare_parser.add_argument("--output", type=Path, default=os.environ.get("GITHUB_OUTPUT"))
    draft_parser = subparsers.add_parser("draft")
    draft_parser.add_argument("--tag", required=True)
    draft_parser.add_argument("--commit", required=True)
    draft_parser.add_argument("--assets", type=Path, required=True)
    draft_parser.add_argument("--repository", default=os.environ.get("GITHUB_REPOSITORY", ""))
    arguments = parser.parse_args()
    try:
        if arguments.operation == "prepare":
            if not arguments.output:
                raise ReleaseError("GITHUB_OUTPUT or --output is required.")
            prepare(arguments.tag, arguments.output)
        else:
            url = create_draft(arguments.tag, arguments.commit, arguments.assets, arguments.repository)
            if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
                with Path(summary).open("a", encoding="utf-8") as stream:
                    stream.write(f"[Release 草稿]({url})\n")
    except (ReleaseError, OSError, json.JSONDecodeError) as error:
        parser.exit(1, f"Release failed: {error}\n")


if __name__ == "__main__":
    main()
