"""Command-line project manager for Video-Piper.

Wraps the .NET build/run/publish workflow so contributors don't have to remember
Uno's conditional multi-targeting or the exact paths. Shells out to `dotnet` and,
for `doctor`, checks for yt-dlp/ffmpeg. Stdlib-only.
"""

from __future__ import annotations

import argparse
import glob
import os
import platform
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

try:
    from vpp import __version__
except ImportError:
    try:
        from . import __version__
    except ImportError:
        __version__ = "0.1.0"

# TFM per host OS, mirroring the conditional <TargetFrameworks> in the app csprojs.
WINDOWS_TFM = "net10.0-windows10.0.26100"
DESKTOP_TFM = "net10.0"  # Skia desktop target (Windows/Linux/macOS)

APPS = {
    "advanced": "VideoPiper/VideoPiper.csproj",
    "simple": "VideoPiper.Simple/VideoPiper.Simple.csproj",
}


# --------------------------------------------------------------------------- #
# Project root discovery
# --------------------------------------------------------------------------- #
def find_project_root(start: Path | None = None) -> Path:
    """Locate the folder containing VideoPiper.sln.

    The solution sits at ``video-piper/VideoPiper.sln`` in this repo, so we check
    each ancestor directory both directly and under a ``video-piper/`` subfolder.
    This works whether you run ``vpp`` from the repo root or from inside it.
    """
    cur = (start or Path.cwd()).resolve()
    for candidate in [cur, *cur.parents]:
        if (candidate / "VideoPiper.sln").is_file():
            return candidate
        if (candidate / "video-piper" / "VideoPiper.sln").is_file():
            return candidate / "video-piper"
    raise SystemExit(
        "error: could not find VideoPiper.sln from the current directory.\n"
        "       Run `vpp` from inside the repository (or a subfolder of it)."
    )


def default_tfm() -> str:
    """The TFM that builds on this host (WinAppSDK only builds on Windows)."""
    return WINDOWS_TFM if platform.system() == "Windows" else DESKTOP_TFM


# --------------------------------------------------------------------------- #
# dotnet helpers
# --------------------------------------------------------------------------- #
def require_dotnet() -> str:
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise SystemExit(
            "error: 'dotnet' was not found on PATH.\n"
            "       Install the .NET 10 SDK: https://dotnet.microsoft.com/download"
        )
    return dotnet


def run_dotnet(args: list[str], cwd: Path) -> int:
    """Run a dotnet command, streaming output live. Returns the exit code."""
    cmd = [require_dotnet(), *args]
    print(f"$ {' '.join(cmd)}", file=sys.stderr)
    try:
        return subprocess.call(cmd, cwd=str(cwd))
    except KeyboardInterrupt:
        print("\ninterrupted", file=sys.stderr)
        return 130


# --------------------------------------------------------------------------- #
# Commands
# --------------------------------------------------------------------------- #
def cmd_build(args: argparse.Namespace) -> int:
    root = find_project_root()
    tfm = args.framework or default_tfm()

    if args.clean:
        rc = run_dotnet(["clean", "VideoPiper.sln", "-v", "quiet"], root)
        if rc != 0:
            return rc

    cmd = ["build", "VideoPiper.sln", "--framework", tfm, "--configuration", args.configuration]
    if not args.incremental:
        cmd.append("--no-incremental")
    return run_dotnet(cmd, root)


def cmd_run(args: argparse.Namespace) -> int:
    root = find_project_root()
    tfm = args.framework or default_tfm()
    proj = APPS[args.app]
    cmd = [
        "run", "--project", proj,
        "--framework", tfm, "--configuration", args.configuration,
    ]
    return run_dotnet(cmd, root)


def cmd_publish(args: argparse.Namespace) -> int:
    root = find_project_root()
    tfm = args.framework or WINDOWS_TFM  # standalone exe publish targets Windows
    app_keys = ["advanced", "simple"] if args.app == "all" else [args.app]

    for key in app_keys:
        if args.output:
            base_out = Path(args.output).resolve()
            out = base_out / key if args.app == "all" else base_out
        elif args.app == "all":
            out = root / f"publish-{key}"
        elif key == "simple":
            out = root / "publish-simple"
        else:
            out = root / "publish"

        cmd = [
            "publish", APPS[key],
            "--framework", tfm,
            "--configuration", args.configuration,
            "-r", args.runtime,
            "-o", str(out),
            "--self-contained", "true" if args.self_contained else "false",
        ]
        rc = run_dotnet(cmd, root)
        if rc != 0:
            return rc
    return 0


def cmd_installer(args: argparse.Namespace) -> int:
    """Package the standalone Release into a Velopack installer and portable ZIP.

    Delegates to ``installer/build_installer.py``, preferring ``uv run`` so no
    Python environment setup is required. The script handles publish
    freshness, icon generation, Velopack packaging and the build itself.
    """
    if platform.system() != "Windows":
        print("error: building the Windows installer is only supported on Windows.", file=sys.stderr)
        return 1

    root = find_project_root()
    repo_root = root if (root / "installer").is_dir() else root.parent
    py_builder = repo_root / "installer" / "build_installer.py"
    if not py_builder.is_file():
        print(f"error: installer build script not found: {py_builder}", file=sys.stderr)
        return 1

    uv = shutil.which("uv")
    if uv:
        cmd = [uv, "run", "--no-project", "python", str(py_builder), "-v", args.app_version]
    else:
        print("notice: uv not found; falling back to the current Python interpreter.", file=sys.stderr)
        cmd = [sys.executable, str(py_builder), "-v", args.app_version]

    if getattr(args, "app", None):
        cmd.extend(["--app", args.app])
    if args.output:
        cmd.extend(["-o", str(args.output)])
    if args.publish:
        cmd.append("--publish")
    if getattr(args, "zip_only", False):
        cmd.append("--zip-only")
    if getattr(args, "velopack_only", False):
        cmd.append("--velopack-only")
    if getattr(args, "msi", False):
        cmd.append("--msi")
    if getattr(args, "upload", False):
        cmd.append("--upload")
    return subprocess.call(cmd)


def _check_tool(name: str, extra_paths: list[str]) -> tuple[bool, str]:
    """Return (found, location). Checks PATH then a few common install spots."""
    found = shutil.which(name)
    if found:
        return True, found
    for p in extra_paths:
        full = Path(p)
        if full.is_file() and os.access(full, os.X_OK):
            return True, str(full)
    return False, ""

def find_vs_msbuild() -> str | None:
    """Locate the full-framework VS MSBuild.exe (needed for the 32-bit Wix 3.x tasks).

    Wix 3.x tasks are 32-bit-in-proc MSBuild tasks that fail to load into the
    .NET 10 / x64 MSBuild 18 runtime (MSB4062). Full-framework VS MSBuild loads
    them fine. Returns None if no install is found.
    """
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


def cmd_doctor(args: argparse.Namespace) -> int:
    print("Video-Piper environment check\n")

    # .NET SDK
    dotnet = shutil.which("dotnet")
    if not dotnet:
        print("  [FAIL] .NET SDK     not found on PATH (install .NET 10 SDK)")
        return 1
    ver = subprocess.run([dotnet, "--version"], capture_output=True, text=True)
    print(f"  [ OK ] .NET SDK     {ver.stdout.strip()}")

    # yt-dlp & ffmpeg (needed at runtime for downloads)
    local_tools = Path.home() / ".local" / "bin"
    for tool in ("yt-dlp", "ffmpeg"):
        found, loc = _check_tool(tool, [str(local_tools / tool), f"/usr/local/bin/{tool}"])
        status = "[ OK ]" if found else "[MISS]"
        detail = loc if found else "not found (app can install it in-app, or add to PATH)"
        print(f"  {status} {tool:<10} {detail}")

    # uv (preferred runner for installer/build_installer.py; optional)
    uv = shutil.which("uv")
    uv_status = "[ OK ]" if uv else "[INFO]"
    uv_detail = uv if uv else "not found (optional; `vpp installer` falls back to the current Python)"
    print(f"  {uv_status} {'uv':<10} {uv_detail}")

    # Velopack CLI (needed for `vpp installer`'s Setup executable; ZIP works without it)
    vpk = shutil.which("vpk")
    if not vpk:
        tool_exe = Path.home() / ".dotnet" / "tools" / "vpk.exe"
        if tool_exe.is_file():
            vpk = str(tool_exe)
    vpk_status = "[ OK ]" if vpk else "[MISS]"
    vpk_detail = vpk if vpk else "not found (`dotnet tool install --global vpk`, or use --zip-only)"
    print(f"  {vpk_status} {'Velopack':<10} {vpk_detail}")

    # WiX toolchain (needed for `vpp installer --msi`; the Velopack installer works without it)
    if platform.system() == "Windows":
        wix_root = os.environ.get("VPP_WIX_DIR") or str(Path(tempfile.gettempdir()) / "wix_root")
        wix_targets = Path(wix_root) / "wix.targets"
        if wix_targets.is_file():
            wix_status, wix_detail = "[ OK ]", f"WiX 3.14 toolchain at {wix_root}"
        else:
            wix_status, wix_detail = "[MISS]", (
                f"WiX 3.14 binaries not found at {wix_root} — extract wix314-binaries.zip there "
                "or set VPP_WIX_DIR (needed for `vpp installer --msi`; the Velopack installer works without it)"
            )
        print(f"  {wix_status} {'WiX':<10} {wix_detail}")

        # Full-framework VS MSBuild (Wix 3.x tasks only load into it, not `dotnet msbuild`)
        vs_msbuild = find_vs_msbuild()
        vs_status = "[ OK ]" if vs_msbuild else "[INFO]"
        vs_detail = vs_msbuild if vs_msbuild else "not found (needed only for `vpp installer --msi`)"
        print(f"  {vs_status} {'VS MSBuild':<10} {vs_detail}")

    try:
        root = find_project_root()
        print(f"\n  [ OK ] project      {root}")
    except SystemExit:
        print("\n  [MISS] project      VideoPiper.sln not found from CWD")
        return 1

    print(f"\nvpp {__version__} — ready to build with `vpp build`.")
    return 0


# --------------------------------------------------------------------------- #
# Parser
# --------------------------------------------------------------------------- #
def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="vpp",
        description="Command-line project manager for the Video-Piper Uno/.NET app.",
    )
    parser.add_argument("--version", action="version", version=f"vpp {__version__}")
    sub = parser.add_subparsers(dest="command", required=True)

    p_build = sub.add_parser("build", help="Build the project (auto-selects target per OS).")
    p_build.add_argument("-f", "--framework", help="Target framework to build (default: host-appropriate).")
    p_build.add_argument("-c", "--configuration", default="Debug", help="Build configuration (default: Debug).")
    p_build.add_argument("--no-incremental", dest="incremental", action="store_false",
                         help="Force a full rebuild (no incremental build).")
    p_build.add_argument("--clean", action="store_true", help="Run `dotnet clean` before building.")
    p_build.set_defaults(func=cmd_build)

    p_run = sub.add_parser("run", help="Build and run an app.")
    p_run.add_argument("--app", choices=["advanced", "simple"], default="advanced",
                       help="Which app to run (default: advanced).")
    p_run.add_argument("-f", "--framework", help="Target framework (default: host-appropriate).")
    p_run.add_argument("-c", "--configuration", default="Debug", help="Configuration (default: Debug).")
    p_run.set_defaults(func=cmd_run)

    p_pub = sub.add_parser("publish", help="Publish a standalone executable.")
    p_pub.add_argument("--app", choices=["advanced", "simple", "all"], default="advanced",
                       help="Which app(s) to publish (default: advanced). Default outputs: "
                            "advanced -> publish, simple -> publish-simple, all -> publish-advanced + publish-simple.")
    p_pub.add_argument("-f", "--framework", default=None,
                       help=f"Target framework (default: {WINDOWS_TFM}).")
    p_pub.add_argument("-c", "--configuration", default="Release", help="Configuration (default: Release).")
    p_pub.add_argument("-r", "--runtime", default="win-x64", help="Runtime identifier (default: win-x64).")
    p_pub.add_argument("-o", "--output",
                       help="Output directory (default: per-app dir under video-piper/; "
                            "with --app all, writes <output>/<app>).")
    p_pub.add_argument("--self-contained", action="store_true",
                       help="Produce a self-contained bundle (default: framework-dependent).")
    p_pub.set_defaults(func=cmd_publish)

    p_inst = sub.add_parser("installer", help="Build Windows Velopack installer or portable distribution package.")
    p_inst.add_argument("--app", choices=["simple", "advanced", "all"], default=None,
                        help="Which app(s) to package (default: all; forwarded to build_installer.py).")
    p_inst.add_argument("-v", "--app-version", default="3.4.4", help="Version string for installer (default: 3.4.4).")
    p_inst.add_argument("-o", "--output", help="Output directory for packages (default: installer/output/<app>/).")
    p_inst.add_argument("--publish", action="store_true", help="Force a fresh `vpp publish` before packaging.")
    p_inst.add_argument("--zip-only", action="store_true", help="Build portable ZIP archive only.")
    p_inst.add_argument("--velopack-only", action="store_true", help="Build the Velopack installer only.")
    p_inst.add_argument("--msi", action="store_true", help="Also build the legacy WiX per-user MSI.")
    p_inst.add_argument("--upload", action="store_true", help="Also upload the Velopack release to GitHub Releases (needs GITHUB_TOKEN).")
    p_inst.set_defaults(func=cmd_installer)

    p_doc = sub.add_parser("doctor", help="Check prerequisites (.NET SDK, yt-dlp, ffmpeg, uv, Velopack, WiX/MSI toolchain).")
    p_doc.set_defaults(func=cmd_doctor)

    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv if argv is not None else sys.argv[1:])
    return args.func(args)


if __name__ == "__main__":
    raise SystemExit(main())
