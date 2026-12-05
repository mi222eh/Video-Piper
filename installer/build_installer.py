"""Build script for Video Piper installers and distribution packages.

Generates:
1. Portable distribution ZIP archive (`VideoPiper-<ver>-win-x64-portable.zip`)
   with embedded `install.py` and a Swedish README.
2. Windows Setup installer (`VideoPiper-Setup-<ver>.exe`) via Inno Setup.
3. Optional WiX per-user MSI (`VideoPiper-<ver>-win-x64.msi`) with `--msi`
   (built by `installer/msi/VideoPiper.wixproj`, WiX 3.14 required).

Usage (uv recommended — no Python environment setup required):

    uv run --no-project installer/build_installer.py              # ZIP + Setup
    uv run --no-project installer/build_installer.py --zip-only   # portable ZIP only
    uv run --no-project installer/build_installer.py --setup-only # Inno Setup exe only
    vpp installer                                                 # same, via the vpp CLI

A plain `python installer/build_installer.py` works too, as long as
`installer/app.ico` is current (see below).

The script itself is stdlib-only. `Pillow` is fetched on demand via
`uv run --with Pillow` when the installer icon has to be (re)generated —
that step needs `uv` on PATH.

Flags:
    -v/--app-version    Version string (default: 3.1.0)
    -o/--output         Output directory (default: installer/output)
    --publish           Force a fresh `dotnet publish` even if the bundle is current
    --zip-only          Build the portable ZIP archive only
    --setup-only        Build the Inno Setup executable only
    --regenerate-icon   Regenerate installer/app.ico from app-icon.png
    --install-iscc      If ISCC is not found, try `winget install JRSoftware.InnoSetup`

Code signing (Authenticode): without a signature, Windows SmartScreen shows
"Windows protected your PC" for the Setup exe and any downloaded exe. Provide a
PFX certificate to sign the app exe (before packaging) and the Setup exe
(after ISCC). Configuration, in order of precedence:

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
from pathlib import Path

APP_NAME = "Video Piper"
APP_VERSION = "3.1.0"
APP_EXE = "VideoPiper.exe"
WINDOWS_TFM = "net10.0-windows10.0.26100"
SETUP_BASENAME = "VideoPiper-Setup"
ZIP_BASENAME = "VideoPiper"

SOURCE_EXTS = {".cs", ".xaml", ".csproj", ".props"}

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


def find_iscc(auto_install: bool = False) -> str | None:
    found = shutil.which("iscc")
    if found:
        return found
    candidates = [
        Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("ProgramFiles(x86)", "")) / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("ProgramFiles", "")) / "Inno Setup 6" / "ISCC.exe",
        Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "Inno Setup 7" / "ISCC.exe",
        Path(os.environ.get("ProgramFiles", "")) / "Inno Setup 7" / "ISCC.exe",
    ]
    for c in candidates:
        if c.is_file():
            return str(c)
    if auto_install:
        winget = shutil.which("winget")
        if winget:
            print("Inno Setup not found — attempting `winget install JRSoftware.InnoSetup`...")
            subprocess.run(
                [
                    winget, "install", "--id", "JRSoftware.InnoSetup", "--exact",
                    "--silent", "--accept-package-agreements", "--accept-source-agreements",
                ],
                check=False,
            )
            found = shutil.which("iscc")
            if found:
                return found
            for c in candidates:
                if c.is_file():
                    return str(c)
    return None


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


def dotnet_publish(repo_root: Path, publish_dir: Path) -> None:
    dotnet = require_dotnet()
    proj = repo_root / "video-piper" / "VideoPiper" / "VideoPiper.csproj"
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


def ensure_published(repo_root: Path, publish_dir: Path, force: bool = False) -> None:
    target_exe = publish_dir / APP_EXE
    stale_reason = None
    if force:
        stale_reason = "--publish requested"
    elif not target_exe.is_file():
        stale_reason = "no published bundle"
    else:
        src_dir = repo_root / "video-piper" / "VideoPiper"
        if new_source_mtime(src_dir) > target_exe.stat().st_mtime:
            stale_reason = "sources are newer than the published bundle"

    if stale_reason is None:
        print("[OK] Published bundle is current, skipping dotnet publish.")
        return

    print(f"[..] Publishing standalone Release (dotnet publish) — {stale_reason}...")
    dotnet_publish(repo_root, publish_dir)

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


def build_portable_zip(publish_dir: Path, output_dir: Path, version: str) -> Path:
    """Pack publish directory + install.py into a portable distribution ZIP."""
    zip_path = output_dir / f"{ZIP_BASENAME}-{version}-win-x64-portable.zip"

    print(f"\nBuilding portable archive: {zip_path.name}...")
    readme_content = f"""{APP_NAME} v{version} - Portable Edition
==============================================

Alternativ 1 - Kör direkt (Portabelt):
  Dubbelklicka på '{APP_EXE}' för att starta Video Piper direkt.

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


def build_inno_setup(repo_root: Path, publish_dir: Path, output_dir: Path, version: str,
                     auto_install: bool) -> Path:
    iscc = find_iscc(auto_install=auto_install)
    if not iscc:
        raise SystemExit(
            "Error: Inno Setup compiler (ISCC.exe) not found.\n"
            "       Install it via `winget install JRSoftware.InnoSetup`\n"
            "       or download from https://jrsoftware.org/isdl.php\n"
            "       (use --zip-only to build just the portable ZIP)"
        )
    print(f"[OK] Inno Setup compiler: {iscc}")

    iss_file = repo_root / "installer" / "VideoPiper.iss"
    setup_name = f"{SETUP_BASENAME}-{version}"
    cmd = [
        iscc,
        "/Qp",
        f"/DMyAppVersion={version}",
        f"/DSourceDir={publish_dir}",
        f"/O{output_dir}",
        f"/F{setup_name}",
        str(iss_file),
    ]
    print(f"\nBuilding Inno Setup installer: {setup_name}.exe...")
    print("$ " + " ".join(cmd), file=sys.stderr)
    subprocess.run(cmd, check=True)

    expected = output_dir / f"{setup_name}.exe"
    if not expected.is_file():
        raise SystemExit(f"Error: expected installer was not produced: {expected}")
    return expected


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
        description="Build Video Piper portable ZIP and Windows Setup installer.",
    )
    parser.add_argument("-v", "--app-version", default=APP_VERSION,
                        help=f"Version string (default: {APP_VERSION}).")
    parser.add_argument("-o", "--output", help="Output directory (default: installer/output).")
    parser.add_argument("--publish", action="store_true", help="Force a fresh dotnet publish.")
    parser.add_argument("--zip-only", action="store_true", help="Build portable ZIP archive only.")
    parser.add_argument("--setup-only", action="store_true", help="Build Inno Setup executable only.")
    parser.add_argument("--msi", action="store_true",
                        help="Also build the WiX per-user MSI (Windows host, WiX 3.14 required).")
    parser.add_argument("--regenerate-icon", action="store_true",
                        help="Regenerate installer/app.ico from app-icon.png (needs uv).")
    parser.add_argument("--install-iscc", action="store_true",
                        help="Try `winget install JRSoftware.InnoSetup` if ISCC is not found.")
    parser.add_argument("--sign-pfx", help="PFX code-signing certificate (or env VPP_SIGN_PFX).")
    parser.add_argument("--sign-password", help="PFX password (or env VPP_SIGN_PFX_PASSWORD).")
    parser.add_argument("--sign-timestamp-url", default=None,
                        help=f"RFC 3161 timestamp server (default: {DEFAULT_TIMESTAMP_URL}).")

    args = parser.parse_args(argv if argv is not None else sys.argv[1:])
    if args.zip_only and args.setup_only:
        parser.error("--zip-only and --setup-only are mutually exclusive.")
    if args.setup_only and platform.system() != "Windows":
        parser.error("the Windows Setup installer can only be built on a Windows host.")

    repo_root = find_repo_root()
    publish_dir = repo_root / "video-piper" / "publish"
    output_dir = Path(args.output).resolve() if args.output else repo_root / "installer" / "output"
    output_dir.mkdir(parents=True, exist_ok=True)

    print("=========================================")
    print(f"  {APP_NAME} Installer & Package Builder")
    print(f"  Version: {args.app_version}")
    print("=========================================")

    ensure_published(repo_root, publish_dir, force=args.publish)
    if not args.zip_only:
        ensure_icon(repo_root, force=args.regenerate_icon)

    signing = resolve_signing(args)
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

    if signing:
        sign_files(signtool, signing, [publish_dir / APP_EXE], "app exe (pre-package)")

    if not args.setup_only:
        results.append(build_portable_zip(publish_dir, output_dir, args.app_version))

    if not args.zip_only:
        setup_exe = build_inno_setup(repo_root, publish_dir, output_dir, args.app_version,
                                     auto_install=args.install_iscc)
        if signing:
            sign_files(signtool, signing, [setup_exe], "Setup exe (post-build)")
        results.append(setup_exe)

    if args.msi:
        msi = build_msi(repo_root, publish_dir, output_dir, args.app_version)
        if signing:
            sign_files(signtool, signing, [msi], "MSI (post-build)")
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
