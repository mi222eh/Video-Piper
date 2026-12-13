"""Build script for Video Piper installers and distribution packages.

Generates:
1. Velopack release (`installer/output/`): a per-user, one-click
   `VideoPiper-<ver>-Setup.exe` installer (no admin/UAC, installs to
   `%LocalAppData%\\VideoPiper`), the `.nupkg` update package, a portable
   bundle, and the `releases.win.json` update feed. This is the recommended
   installer — the .NET-native equivalent of Squirrel.Windows (Electron).
2. Portable distribution ZIP archive (`VideoPiper-<ver>-win-x64-portable.zip`)
   with embedded `install.py` and a Swedish README.
3. Legacy WiX per-user MSI (`VideoPiper-<ver>-win-x64.msi`) with `--msi`
   (built by `installer/msi/VideoPiper.wixproj`, WiX 3.14 required).

Usage (uv recommended — no Python environment setup required):

    uv run --no-project installer/build_installer.py              # Velopack + ZIP
    uv run --no-project installer/build_installer.py --zip-only   # portable ZIP only
    uv run --no-project installer/build_installer.py --velopack-only  # Velopack only
    uv run --no-project installer/build_installer.py --upload     # also publish to GitHub
    vpp installer                                                 # same, via the vpp CLI

A plain `python installer/build_installer.py` works too, as long as
`installer/app.ico` is current (see below).

The script itself is stdlib-only. `Pillow` is fetched on demand via
`uv run --with Pillow` when the installer icon has to be (re)generated —
that step needs `uv` on PATH. The Velopack CLI (`Velopack.Cli` .NET tool) is
installed on demand via `dotnet tool install --global Velopack.Cli`.

Flags:
    -v/--app-version    Version string (default: 3.4.4)
    -o/--output         Output directory (default: installer/output)
    --publish           Force a fresh `dotnet publish` even if the bundle is current
    --zip-only          Build the portable ZIP archive only
    --velopack-only     Build the Velopack release only
    --msi               Also build the legacy WiX per-user MSI
    --upload            Also upload the Velopack release to GitHub Releases
                        (requires GITHUB_TOKEN / GH_TOKEN env var)
    --regenerate-icon   Regenerate installer/app.ico from app-icon.png

Code signing (Authenticode): without a signature, Windows SmartScreen shows
"Windows protected your PC" for the Setup exe and any downloaded exe. Provide a
PFX certificate to sign the app exe (before packaging) and the Setup exe
(after packing). Configuration, in order of precedence:

    --sign-pfx PATH            ...or env VPP_SIGN_PFX (required to enable signing)
    --sign-password SECRET     ...or env VPP_SIGN_PFX_PASSWORD
    --sign-timestamp-url URL   ...or env VPP_SIGN_TIMESTAMP_URL
                               (default: http://timestamp.digicert.com)

A self-signed PFX only proves the pipeline locally; a *trusted* certificate
(commercial OV/EV, or Azure Trusted Signing) is required to actually remove
the SmartScreen warning for other machines.

Publish freshness: the standalone bundle is republished automatically when
`VideoPiper.exe` is missing, `--publish` is given, or any C#/XAML source file
is newer than the published exe (prevents packaging a stale build).
"""

from __future__ import annotations

import argparse
import hashlib
import os
import platform
import shutil
import subprocess
import tempfile
import sys
import zipfile
from dataclasses import dataclass
from pathlib import Path

from velopack import (  # noqa: E402  (same-directory module)
    DEFAULT_REPO_URL,
    build_velopack,
    upload_github,
)

APP_VERSION = "3.4.4"
WINDOWS_TFM = "net10.0-windows10.0.26100"


@dataclass(frozen=True)
class AppConfig:
    """Per-app installer/packaging configuration (docs/simple-and-advanced-modes.md §8.1)."""

    key: str
    name: str           # product display name (shortcuts, Start menu, portable README)
    exe: str            # main executable name (publish output + Velopack mainExe)
    pack_id: str        # Velopack package id → artifact names + %LocalAppData%\<packId>
    zip_basename: str   # portable ZIP base name
    channel: str        # Velopack update channel (releases.<channel>.json feed)
    csproj: str         # project file, relative to repo root
    src_dirs: tuple     # source dirs scanned for the freshness check (repo-root relative)


APPS = {
    "advanced": AppConfig(
        key="advanced",
        name="Video Piper",
        exe="VideoPiper.exe",
        pack_id="VideoPiper",
        zip_basename="VideoPiper",
        channel="win",
        csproj="video-piper/VideoPiper/VideoPiper.csproj",
        src_dirs=("video-piper/VideoPiper", "video-piper/VideoPiper.Core", "video-piper/VideoPiper.Shared"),
    ),
    "simple": AppConfig(
        key="simple",
        name="Video Piper Enkel",
        exe="VideoPiperSimple.exe",
        pack_id="VideoPiperSimple",
        zip_basename="VideoPiperSimple",
        channel="win-simple",
        csproj="video-piper/VideoPiper.Simple/VideoPiper.Simple.csproj",
        src_dirs=("video-piper/VideoPiper.Simple", "video-piper/VideoPiper.Core", "video-piper/VideoPiper.Shared"),
    ),
}
DEFAULT_CHANNEL = APPS["advanced"].channel

SOURCE_EXTS = {".cs", ".xaml", ".csproj", ".props", ".targets"}

DEFAULT_TIMESTAMP_URL = "http://timestamp.digicert.com"


def find_repo_root() -> Path:
    cur = Path(__file__).resolve().parent
    for candidate in [cur, *cur.parents]:
        if (candidate / "video-piper" / "VideoPiper.sln").is_file():
            return candidate
    raise SystemExit("Error: Could not locate repository root (video-piper/VideoPiper.sln).")


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while chunk := f.read(1024 * 1024):
            h.update(chunk)
    return h.hexdigest().upper()


def require_dotnet() -> str:
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise SystemExit("Error: 'dotnet' not found on PATH. Install the .NET 10 SDK first.")
    return dotnet


def find_vs_msbuild() -> str | None:
    """Locate the full-framework VS MSBuild.exe (needed for the 32-bit Wix 3.x tasks).

    Wix 3.x tasks are 32-bit-in-proc MSBuild tasks that fail to load into the
    .NET 10 / x64 MSBuild 18 runtime (MSB4062). Full-framework VS MSBuild loads
    them fine. Returns None if no install is found.
    """
    import glob
    candidates = glob.glob(
        r"C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\MSBuild.exe"
    )
    candidates = [c for c in candidates if Path(c).is_file()]
    if not candidates:
        return None
    # Highest version wins — sort by (major, minor) tuple
    def version_key(path: str):
        parts = Path(path).parts
        try:
            major = int(parts[parts.index("Microsoft Visual Studio") + 1])
            minor = parts[parts.index("Microsoft Visual Studio") + 2]
            try:
                minor_num = int(minor)
            except ValueError:
                minor_num = 0
            return (major, minor_num)
        except (ValueError, IndexError):
            return (0, 0)
    candidates.sort(key=version_key, reverse=True)
    return candidates[0]


def require_uv() -> str:
    uv = shutil.which("uv")
    if not uv:
        raise SystemExit(
            "Error: 'uv' not found on PATH (needed for on-demand Pillow icon generation).\n"
            "       Install it: https://docs.astral.sh/uv/"
        )
    return uv


def new_source_mtime(src_dir: Path) -> float:
    """Newest mtime of C#/XAML sources under src_dir (bin/obj skipped)."""
    newest = 0.0
    for root, dirs, files in os.walk(src_dir):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj")]
        for name in files:
            p = Path(root) / name
            if p.suffix.lower() in SOURCE_EXTS:
                newest = max(newest, p.stat().st_mtime)
    return newest


def dotnet_publish(repo_root: Path, publish_dir: Path, app: AppConfig) -> None:
    dotnet = require_dotnet()
    proj = repo_root / app.csproj
    cmd = [
        dotnet, "publish", str(proj),
        "-f", WINDOWS_TFM,
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained", "true",
        "-o", str(publish_dir),
    ]
    print("$ " + " ".join(cmd), file=sys.stderr)
    subprocess.run(cmd, check=True)


def ensure_published(repo_root: Path, publish_dir: Path, app: AppConfig, force: bool = False) -> None:
    target_exe = publish_dir / app.exe
    stale_reason = None
    if force:
        stale_reason = "--publish requested"
    elif not target_exe.is_file():
        stale_reason = "no published bundle"
    else:
        newest = 0.0
        for src in app.src_dirs:
            src_dir = repo_root / src
            if src_dir.is_dir():
                newest = max(newest, new_source_mtime(src_dir))
        if newest > target_exe.stat().st_mtime:
            stale_reason = "sources are newer than the published bundle"

    if stale_reason is None:
        print("[OK] Published bundle is current, skipping dotnet publish.")
        return

    print(f"[..] Publishing standalone Release (dotnet publish) — {stale_reason}...")
    dotnet_publish(repo_root, publish_dir, app)

    if not target_exe.is_file():
        raise SystemExit(f"Error: {target_exe} was not found after publish.")
    print(f"[OK] Published bundle: {publish_dir}")


def ensure_icon(repo_root: Path, force: bool = False) -> Path:
    """Make sure installer/app.ico is current, regenerating from app-icon.png via Pillow."""
    ico = repo_root / "installer" / "app.ico"
    png = repo_root / "app-icon.png"
    if not force and ico.is_file() and ico.stat().st_mtime >= png.stat().st_mtime:
        return ico

    if not png.is_file():
        raise SystemExit(f"Error: source icon not found: {png}")

    uv = require_uv()
    script = repo_root / "installer" / "convert_icon.py"
    print("[..] Regenerating installer icon (Pillow via uv)...")
    cmd = [uv, "run", "--no-project", "--with", "Pillow", "python",
           str(script), str(png), str(ico)]
    print("$ " + " ".join(cmd), file=sys.stderr)
    subprocess.run(cmd, check=True)
    if not ico.is_file():
        raise SystemExit(f"Error: icon generation did not produce {ico}")
    return ico


def find_signtool() -> str | None:
    found = shutil.which("signtool")
    if found:
        return found
    kits_root = Path(os.environ.get("ProgramFiles(x86)", "")) / "Windows Kits" / "10" / "bin"
    if kits_root.is_dir():
        versions = sorted((d.name for d in kits_root.iterdir() if d.name[0].isdigit()),
                          reverse=True)
        for ver in versions:
            for arch in ("x64", "x86", ""):
                cand = kits_root / ver / arch / "signtool.exe"
                if cand.is_file():
                    return str(cand)
        for arch in ("x64", "x86"):
            cand = kits_root / arch / "signtool.exe"
            if cand.is_file():
                return str(cand)
    ack = Path(os.environ.get("ProgramFiles(x86)", "")) / "Windows Kits" / "10" \
        / "App Certification Kit" / "signtool.exe"
    if ack.is_file():
        return str(ack)
    return None


def resolve_signing(args: argparse.Namespace) -> dict | None:
    """Return signing config from CLI flags/env, or None when signing is disabled."""
    pfx = args.sign_pfx or os.environ.get("VPP_SIGN_PFX")
    if not pfx:
        return None
    pfx_path = Path(pfx)
    if not pfx_path.is_file():
        raise SystemExit(f"Error: signing certificate not found: {pfx_path}")
    password = args.sign_password or os.environ.get("VPP_SIGN_PFX_PASSWORD") or ""
    timestamp = args.sign_timestamp_url \
        or os.environ.get("VPP_SIGN_TIMESTAMP_URL") or DEFAULT_TIMESTAMP_URL
    return {"pfx": str(pfx_path), "password": password, "timestamp": timestamp}


def sign_files(signtool: str, config: dict, paths: list[Path], label: str) -> None:
    """Authenticode-sign the given files in place (SHA-256 digest + RFC 3161 timestamp)."""
    targets = [p for p in paths if p.is_file()]
    if not targets:
        raise SystemExit(f"Error: nothing to sign for {label}: paths missing on disk.")
    cmd = [
        signtool, "sign",
        "/fd", "SHA256",
        "/tr", config["timestamp"], "/td", "SHA256",
        "/f", config["pfx"],
    ]
    if config["password"]:
        cmd += ["/p", config["password"]]
    cmd += [str(p) for p in targets]
    print(f"\nSigning ({label}): {[p.name for p in targets]}")
    print("$ signtool sign /fd SHA256 /tr <timestamp> /f <pfx> ...", file=sys.stderr)
    subprocess.run(cmd, check=True)


def build_portable_zip(publish_dir: Path, output_dir: Path, version: str, app: AppConfig) -> Path:
    """Pack publish directory + install.py into a portable distribution ZIP."""
    zip_path = output_dir / f"{app.zip_basename}-{version}-win-x64-portable.zip"

    print(f"\nBuilding portable archive: {zip_path.name}...")
    readme_content = f"""{app.name} v{version} - Portable Edition
==============================================

Alternativ 1 - Kör direkt (Portabelt):
  Dubbelklicka på '{app.exe}' för att starta {app.name} direkt.

Alternativ 2 - Installera på datorn:
  Öppna en terminal i denna mapp och kör:
    python install.py
  Detta skapar Startmeny- och Skrivbordsgenvägar samt
  registrerar programmet i Windows Appar & Funktioner.

Avinstallera:
  Kör 'python install.py --uninstall' eller avinstallera via
  Windows Inställningar -> Appar.
"""

    install_py = Path(__file__).resolve().parent / "install.py"

    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for root, _, files in os.walk(publish_dir):
            for file in files:
                full_path = Path(root) / file
                rel_path = full_path.relative_to(publish_dir)
                zf.write(full_path, arcname=str(rel_path))

        if install_py.is_file():
            zf.write(install_py, arcname="install.py")

        zf.writestr("README.txt", readme_content)

    return zip_path


def build_velopack_release(repo_root: Path, publish_dir: Path, output_dir: Path, version: str,
                           app: AppConfig, channel: str | None = None,
                           release_notes: Path | None = None) -> list[Path]:
    """Package the published bundle with Velopack (per-user one-click installer).

    Returns the list of release artifacts produced in ``output_dir``.
    """
    channel = channel or app.channel
    build_velopack(
        repo_root,
        publish_dir,
        output_dir,
        version,
        pack_id=app.pack_id,
        main_exe=app.exe,
        pack_title=app.name,
        channel=channel,
        release_notes=release_notes,
    )
    artifacts = [
        output_dir / f"{app.pack_id}-{channel}-Setup.exe",
        output_dir / f"{app.pack_id}-{version}-full.nupkg",
        output_dir / f"{app.pack_id}-{channel}-Portable.zip",
        output_dir / f"releases.{channel}.json",
        output_dir / f"assets.{channel}.json",
    ]
    return [p for p in artifacts if p.is_file()]


def build_msi(repo_root: Path, publish_dir: Path, output_dir: Path, version: str) -> Path:
    """Build the WiX 3.14 per-user MSI (installer/msi/VideoPiper.wixproj)."""
    if platform.system() != "Windows":
        raise SystemExit("Error: the MSI can only be built on a Windows host.")

    wixproj = repo_root / "installer" / "msi" / "VideoPiper.wixproj"
    if not wixproj.is_file():
        raise SystemExit(f"Error: WiX project not found: {wixproj}")

    # Wix 3.x tasks only load into full-framework VS MSBuild (not dotnet msbuild)
    vs_msbuild = find_vs_msbuild()
    if not vs_msbuild:
        raise SystemExit(
            "Error: full-framework VS MSBuild.exe not found under "
            "C:\\Program Files\\Microsoft Visual Studio\\*\\*\\MSBuild\\Current\\Bin\\.\n"
            "       The Wix 3.x tasks require it (they fail to load into `dotnet msbuild`)."
        )

    wix_root = os.environ.get("VPP_WIX_DIR") or str(Path(tempfile.gettempdir()) / "wix_root")
    wix_targets = Path(wix_root) / "wix.targets"
    if not wix_targets.is_file():
        raise SystemExit(
            f"Error: WiX toolchain not found at {wix_root}.\n"
            "       Extract wix314-binaries.zip there, or set VPP_WIX_DIR to its "
            "location, then retry. (The ps1 fallback is installer/msi/build_msi.ps1.)"
        )

    cmd = [
        vs_msbuild, str(wixproj),
        "-p:PublishDir=" + str(publish_dir),
        "-p:ProductVersion=" + version,
        "-p:WixInstallPath=" + wix_root,
        "-p:WixTargetsPath=" + str(wix_targets),
    ]
    print(f"\nBuilding WiX MSI: VideoPiper-{version}-win-x64.msi...")
    print("$ " + " ".join(cmd), file=sys.stderr)
    subprocess.run(cmd, check=True)

    expected = output_dir / f"VideoPiper-{version}-win-x64.msi"
    if not expected.is_file():
        raise SystemExit(f"Error: expected MSI was not produced: {expected}")
    return expected


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="build_installer.py",
        description="Build Video Piper (Simple + Advanced) portable ZIP and Velopack installers.",
    )
    parser.add_argument("--app", choices=["simple", "advanced", "all"], default="all",
                        help="Which app(s) to build (default: all).")
    parser.add_argument("-v", "--app-version", default=APP_VERSION,
                        help=f"Version string (default: {APP_VERSION}).")
    parser.add_argument("-o", "--output",
                        help="Output directory (default: installer/output/<app>/ per app).")
    parser.add_argument("--publish", action="store_true", help="Force a fresh dotnet publish.")
    parser.add_argument("--zip-only", action="store_true", help="Build portable ZIP archive only.")
    parser.add_argument("--velopack-only", action="store_true",
                        help="Build the Velopack release only (no portable ZIP).")
    parser.add_argument("--msi", action="store_true",
                        help="Also build the legacy WiX per-user MSI (Windows host, WiX 3.14 required).")
    parser.add_argument("--upload", action="store_true",
                        help="Also upload the Velopack release to GitHub Releases "
                             "(requires GITHUB_TOKEN / GH_TOKEN env var).")
    parser.add_argument("--channel", default=None,
                        help="Velopack update channel override (default: per-app "
                             "advanced=win, simple=win-simple).")
    parser.add_argument("--repo-url", default=DEFAULT_REPO_URL,
                        help=f"GitHub repo URL for --upload (default: {DEFAULT_REPO_URL}).")
    parser.add_argument("--regenerate-icon", action="store_true",
                        help="Regenerate installer/app.ico from app-icon.png (needs uv).")
    parser.add_argument("--sign-pfx", help="PFX code-signing certificate (or env VPP_SIGN_PFX).")
    parser.add_argument("--sign-password", help="PFX password (or env VPP_SIGN_PFX_PASSWORD).")
    parser.add_argument("--sign-timestamp-url", default=None,
                        help=f"RFC 3161 timestamp server (default: {DEFAULT_TIMESTAMP_URL}).")

    args = parser.parse_args(argv if argv is not None else sys.argv[1:])
    if args.zip_only and args.velopack_only:
        parser.error("--zip-only and --velopack-only are mutually exclusive.")
    if args.velopack_only and platform.system() != "Windows":
        parser.error("the Velopack installer can only be built on a Windows host.")

    repo_root = find_repo_root()
    base_output = Path(args.output).resolve() if args.output else repo_root / "installer" / "output"

    app_keys = ["advanced", "simple"] if args.app == "all" else [args.app]

    print("=========================================")
    print(f"  Video Piper Installer & Package Builder")
    print(f"  Version: {args.app_version}  App: {args.app}")
    print("=========================================")

    if not args.zip_only:
        ensure_icon(repo_root, force=args.regenerate_icon)

    signing = resolve_signing(args)
    signtool: str | None = None
    if signing:
        signtool = find_signtool()
        if not signtool:
            raise SystemExit(
                "Error: signing requested but signtool.exe not found.\n"
                "       Install the Windows SDK or set PATH to include it."
            )
        print(f"[OK] Code signing enabled ({signtool})")
    else:
        print("[--] No code signing configured (VPP_SIGN_PFX unset) — "
              "Windows SmartScreen will warn 'Windows protected your PC' "
              "for unsigned downloads.")

    results: list[Path] = []

    for key in app_keys:
        app = APPS[key]
        publish_dir = repo_root / "video-piper" / f"publish-{key}"
        output_dir = base_output / key
        output_dir.mkdir(parents=True, exist_ok=True)

        print(f"\n--- Building {app.name} ({key}) ---")

        ensure_published(repo_root, publish_dir, app, force=args.publish)

        if signing and signtool:
            sign_files(signtool, signing, [publish_dir / app.exe], f"{key} app exe (pre-package)")

        if not args.velopack_only:
            results.append(build_portable_zip(publish_dir, output_dir, args.app_version, app))

        if not args.zip_only:
            release_notes = repo_root / "installer" / "release-notes.md"
            velopack_artifacts = build_velopack_release(
                repo_root, publish_dir, output_dir, args.app_version,
                app,
                channel=args.channel,
                release_notes=release_notes if release_notes.is_file() else None,
            )
            if signing and signtool:
                sign_files(signtool, signing,
                           [p for p in velopack_artifacts if p.suffix == ".exe"],
                           f"{key} Velopack Setup exe (post-pack)")
            results.extend(velopack_artifacts)

            if args.upload:
                upload_github(output_dir, args.app_version, repo_url=args.repo_url,
                              channel=args.channel or app.channel)

        if args.msi:
            msi = build_msi(repo_root, publish_dir, output_dir, args.app_version)
            if signing and signtool:
                sign_files(signtool, signing, [msi], f"{key} MSI (post-build)")
            results.append(msi)

    print("\n=========================================")
    print("  Build Summary")
    print("=========================================")
    for path in results:
        size_mb = path.stat().st_size / (1024 * 1024)
        print(f"File:   {path.name}")
        print(f"Path:   {path}")
        print(f"Size:   {size_mb:.2f} MB ({path.stat().st_size:,} bytes)")
        print(f"SHA256: {sha256_file(path)}\n")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
