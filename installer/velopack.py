"""Velopack packaging for Video Piper — per-user, one-click Windows installer.

Velopack is the .NET-native equivalent of Squirrel.Windows (what Electron apps
use): the user runs a single `Setup.exe`, it installs silently per-user to
`%LocalAppData%\\{packId}` (no admin / no UAC prompt), registers in Add/Remove
Programs, and ships with an update source (GitHub Releases) so future versions
can be applied silently in the background — the "Electron-like" experience.

This module is intentionally small:

- :func:`resolve_vpk` locates the Velopack CLI (``vpk`` on PATH, or the
  ``vpk`` .NET tool; auto-installed on demand).
- :func:`build_velopack` invokes ``vpk pack`` to produce the release artifacts
  (Setup.exe, .nupkg, portable zip, releases.win.json feed) into
  ``installer/output``.
- :func:`upload_github` optionally publishes the release to a GitHub
  Repository (``vpk upload github``). Requires the ``GITHUB_TOKEN`` env var —
  the ``gh`` CLI is *not* used because the build script is stdlib-only and the
  vpk CLI needs an OAuth token, not a gh session.

Usage from :mod:`build_installer` (or directly for manual runs)::

    python -m installer.velopack --version 3.1.0 --publish-dir <dir> --output-dir <dir>

Or via the top-level build script::

    uv run --no-project installer/build_installer.py --velopack-only
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

APP_NAME = "Video Piper"
APP_ID = "VideoPiper"
MAIN_EXE = "VideoPiper.exe"
DEFAULT_CHANNEL = "win"
DEFAULT_REPO_URL = "https://github.com/mi222eh/Video-Piper"


# --------------------------------------------------------------------------- #
# CLI resolution
# --------------------------------------------------------------------------- #
def resolve_vpk(auto_install: bool = True) -> str | None:
    """Return a command that runs the Velopack CLI, or None if unavailable.

    Preference order:
      1. ``vpk`` already on PATH (the .NET tool's executable).
      2. The ``vpk`` .NET tool installed globally (``dotnet tool list`` shows
         it); invoked via its installed path (the tool path may not be on PATH
         in the current process).
      3. (optional) auto-install via ``dotnet tool install --global vpk``.
    """
    vpk = shutil.which("vpk")
    if vpk:
        return vpk

    dotnet = shutil.which("dotnet")
    if not dotnet:
        return None

    # The tool's executable lives in %USERPROFILE%\.dotnet\tools\vpk.exe
    tool_exe = Path.home() / ".dotnet" / "tools" / "vpk.exe"
    if tool_exe.is_file():
        return str(tool_exe)

    if not auto_install:
        return None

    print("[..] Installing vpk (Velopack CLI .NET tool) — one-time setup...")
    cmd = [dotnet, "tool", "install", "--global", "vpk"]
    print("$ " + " ".join(cmd), file=sys.stderr)
    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0:
        print(f"[!!] dotnet tool install failed: {result.stderr.strip()}", file=sys.stderr)
        return None
    if tool_exe.is_file():
        return str(tool_exe)
    return "vpk"


# --------------------------------------------------------------------------- #
# Pack
# --------------------------------------------------------------------------- #
def build_velopack(
    repo_root: Path,
    publish_dir: Path,
    output_dir: Path,
    version: str,
    *,
    pack_id: str = APP_ID,
    main_exe: str = MAIN_EXE,
    pack_title: str = APP_NAME,
    install_vpk: bool = True,
    channel: str = DEFAULT_CHANNEL,
    release_notes: Path | None = None,
    shortcuts: str = "StartMenuRoot",
    inst_location: str = "PerUser",
) -> Path:
    """Run ``vpk pack`` and return the output directory containing the release.

    Produces (in ``output_dir``):
      - ``{pack_id}-{channel}-Setup.exe``  — the one-click per-user installer
      - ``{pack_id}-{version}-full.nupkg`` — the full update package
      - ``{pack_id}-{channel}-Portable.zip`` — portable bundle (Velopack-managed)
      - ``releases.{channel}.json``       — the update feed index
      - ``assets.{channel}.json``         — build asset manifest

    ``--shortcuts StartMenuRoot`` deliberately skips the desktop shortcut: the
    user's existing desktop shortcut (from the previous Inno/portable install)
    keeps working, and Velopack never touches it.
    """
    vpk = resolve_vpk(auto_install=install_vpk)
    if not vpk:
        raise SystemExit(
            "Error: Velopack CLI (vpk) not found.\n"
            "       Install it with:  dotnet tool install --global vpk\n"
            "       (or add `vpk` to PATH)."
        )

    output_dir.mkdir(parents=True, exist_ok=True)

    cmd = [
        *vpk.split(),
        "pack",
        "--packId", pack_id,
        "--packVersion", version,
        "--packDir", str(publish_dir),
        "--mainExe", main_exe,
        "--packTitle", pack_title,
        "--packAuthors", pack_title,
        "--outputDir", str(output_dir),
        "--channel", channel,
        "--runtime", "win-x64",
        "--icon", str(repo_root / "installer" / "app.ico"),
        "--shortcuts", shortcuts,
        "--instLocation", inst_location,
    ]
    # Default exclude (.pdb) is kept: we do not ship debug symbols.

    if release_notes and release_notes.is_file():
        cmd += ["--releaseNotes", str(release_notes)]

    print(f"\nBuilding Velopack release: {pack_id} {version} (channel {channel})...")
    print("$ " + " ".join(cmd), file=sys.stderr)
    subprocess.run(cmd, check=True)

    setup_exe = output_dir / f"{pack_id}-{channel}-Setup.exe"
    if not setup_exe.is_file():
        # vpk may name it differently; surface whatever Setup.exe it produced.
        candidates = sorted(output_dir.glob("*Setup.exe"))
        if candidates:
            setup_exe = candidates[-1]
        else:
            raise SystemExit(f"Error: Velopack did not produce a Setup.exe in {output_dir}")
    return output_dir


# --------------------------------------------------------------------------- #
# Upload (optional)
# --------------------------------------------------------------------------- #
def upload_github(
    output_dir: Path,
    version: str,
    *,
    repo_url: str = DEFAULT_REPO_URL,
    token: str | None = None,
    channel: str = DEFAULT_CHANNEL,
    pre: bool = True,
    publish: bool = True,
    merge: bool = True,
    timeout_minutes: int = 30,
) -> None:
    """Upload the packed release to GitHub Releases via ``vpk upload github``.

    Requires ``GITHUB_TOKEN`` (or ``token=``). The ``gh`` CLI is not used.
    """
    token = token or os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if not token:
        raise SystemExit(
            "Error: GITHUB_TOKEN (or GH_TOKEN) is required to upload the release.\n"
            "       Create a personal access token with `repo` scope at\n"
            "       https://github.com/settings/tokens"
        )

    vpk = resolve_vpk(auto_install=False)
    if not vpk:
        raise SystemExit("Error: Velopack CLI (vpk) not found — run a pack first.")

    cmd = [
        *vpk.split(),
        "upload", "github",
        "--outputDir", str(output_dir),
        "--repoUrl", repo_url,
        "--token", token,
        "--channel", channel,
        "--timeout", str(timeout_minutes),
    ]
    if pre:
        cmd.append("--pre")
    if publish:
        cmd.append("--publish")
    if merge:
        cmd.append("--merge")

    print(f"\nUploading Velopack release to GitHub ({repo_url})...")
    # Never echo the token.
    print("$ vpk upload github --outputDir <dir> --repoUrl <url> --token *** ...", file=sys.stderr)
    subprocess.run(cmd, check=True)


# --------------------------------------------------------------------------- #
# Manual CLI
# --------------------------------------------------------------------------- #
def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="velopack",
        description="Package Video Piper with Velopack (per-user one-click installer).",
    )
    parser.add_argument("--version", "-v", required=True, help="App version (semver2).")
    parser.add_argument("--publish-dir", required=True, help="Directory with the published app.")
    parser.add_argument("--output-dir", required=True, help="Where to write the release.")
    parser.add_argument("--channel", default=DEFAULT_CHANNEL, help=f"Update channel (default {DEFAULT_CHANNEL}).")
    parser.add_argument("--pack-id", default=APP_ID,
                        help=f"Velopack package id / app identity (default {APP_ID}).")
    parser.add_argument("--main-exe", default=MAIN_EXE,
                        help=f"Main executable name in the publish dir (default {MAIN_EXE}).")
    parser.add_argument("--pack-title", default=APP_NAME,
                        help=f"Pack title / product name (default {APP_NAME}).")
    parser.add_argument("--release-notes", help="Markdown release notes file.")
    parser.add_argument("--shortcuts", default="StartMenuRoot",
                        help="Shortcut locations (default StartMenuRoot; add ,Desktop for desktop).")
    parser.add_argument("--inst-location", default="PerUser", choices=["PerUser", "PerMachine", "Either"],
                        help="MSI install scope (default PerUser).")
    parser.add_argument("--upload", action="store_true",
                        help="Also upload to GitHub Releases (needs GITHUB_TOKEN).")
    parser.add_argument("--repo-url", default=DEFAULT_REPO_URL, help="GitHub repo URL for upload.")
    parser.add_argument("--no-install-vpk", action="store_true",
                        help="Do not auto-install the Velopack.Cli dotnet tool.")
    args = parser.parse_args(argv if argv is not None else sys.argv[1:])

    repo_root = Path(__file__).resolve().parent.parent
    build_velopack(
        repo_root,
        Path(args.publish_dir),
        Path(args.output_dir),
        args.version,
        pack_id=args.pack_id,
        main_exe=args.main_exe,
        pack_title=args.pack_title,
        install_vpk=not args.no_install_vpk,
        channel=args.channel,
        release_notes=Path(args.release_notes) if args.release_notes else None,
        shortcuts=args.shortcuts,
        inst_location=args.inst_location,
    )

    if args.upload:
        upload_github(
            Path(args.output_dir),
            args.version,
            repo_url=args.repo_url,
            channel=args.channel,
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())