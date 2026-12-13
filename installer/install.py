"""Video Piper Python Installer & Uninstaller for Windows.

Installs Video Piper to %LOCALAPPDATA%\\Programs\\Video Piper (or a custom path),
creates Start Menu and Desktop shortcuts, and registers with Windows Add/Remove Programs.
Zero third-party dependencies — standard library only.
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

APP_URL = "https://github.com/mi222eh/Video-Piper"
# Fallback version only; the real version is read from the installed exe
# (see detect_version) so Add/Remove Programs never shows a stale version.
APP_VERSION_FALLBACK = "3.4.2"


# --------------------------------------------------------------------------- #
# App identity (detected from the exe present in the source/target dir)
# --------------------------------------------------------------------------- #
# Both apps ship the same install.py (build_installer.py copies it into each
# portable ZIP). Instead of baking constants per ZIP, detect which known exe is
# in the directory and derive the app name / install dir / shortcuts / registry
# key from it. The Advanced app keeps today's identity exactly (VideoPiper.exe,
# "Video Piper", Uninstall\VideoPiper); the Simple app gets its own so removing
# one never touches the other's shortcuts, registry entry or running process.
KNOWN_APPS = (
    # (key, exe, display name, install dir name, Start-menu/desktop shortcut base, reg key suffix)
    ("advanced", "VideoPiper.exe", "Video Piper", "Video Piper", "Video Piper", "VideoPiper"),
    ("simple", "VideoPiperSimple.exe", "Video Piper Enkel", "Video Piper Simple", "Video Piper Simple", "VideoPiperSimple"),
)
DEFAULT_APP = KNOWN_APPS[0]

# Module-level identity, resolved by _detect_app() or --app before any use.
_app = DEFAULT_APP
_app_forced = False


def _detect_app(search_dirs=None, force: bool = False) -> tuple:
    """Detect which known app's exe is present; fall back to the default (advanced)."""
    global _app
    if _app_forced and not force:
        return _app
    dirs = []
    if search_dirs:
        dirs.extend(search_dirs)
    dirs.append(Path(__file__).resolve().parent)
    for d in dirs:
        if d is None:
            continue
        for entry in KNOWN_APPS:
            if (d / entry[1]).is_file():
                _app = entry
                return _app
    if not _app_forced:
        _app = DEFAULT_APP
    return _app


def app_key() -> str:
    return _app[0]


def app_exe() -> str:
    return _app[1]


def app_name() -> str:
    return _app[2]


def install_dir_name() -> str:
    return _app[3]


def shortcut_base() -> str:
    return _app[4]


def uninstall_reg_key() -> str:
    return rf"Software\Microsoft\Windows\CurrentVersion\Uninstall\{_app[5]}"


def detect_version(install_dir: Path | None = None) -> str:
    """Read the app version from the installed VideoPiper.exe file version.

    Falls back to APP_VERSION_FALLBACK when the exe is missing or has no
    version resource. Used for the Add/Remove Programs (App Paths) registry
    entry so the displayed version always matches the installed binary.
    """
    if install_dir is None:
        install_dir = get_default_install_dir()
    exe = install_dir / app_exe()
    if exe.is_file():
        try:
            import win32api  # type: ignore
            _, _, _, _, version = win32api.GetFileVersionInfo(str(exe), "\\")
            ms, ls = version & 0xFFFF, (version >> 16) & 0xFFFF
            return f"{ms}.{ls}"
        except Exception:
            pass
        try:
            import subprocess
            out = subprocess.run(
                ["powershell", "-NoProfile", "-Command",
                 f"(Get-Item '{exe}').VersionInfo.ProductVersion"],
                capture_output=True, text=True, timeout=15,
            )
            ver = out.stdout.strip()
            if ver and ver.lower() not in ("null", ""):
                return ver
        except Exception:
            pass
    return APP_VERSION_FALLBACK


# --------------------------------------------------------------------------- #
# Paths & Environment
# --------------------------------------------------------------------------- #
def get_default_install_dir() -> Path:
    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        return Path(local_app_data) / "Programs" / install_dir_name()
    return Path.home() / "AppData" / "Local" / "Programs" / install_dir_name()


def get_start_menu_shortcut_path() -> Path:
    app_data = os.environ.get("APPDATA")
    if app_data:
        programs = Path(app_data) / "Microsoft" / "Windows" / "Start Menu" / "Programs"
    else:
        programs = Path.home() / "AppData" / "Roaming" / "Microsoft" / "Windows" / "Start Menu" / "Programs"
    return programs / f"{shortcut_base()}.lnk"


def get_desktop_shortcut_path() -> Path:
    userprofile = os.environ.get("USERPROFILE")
    if userprofile:
        desktop = Path(userprofile) / "Desktop"
    else:
        desktop = Path.home() / "Desktop"
    return desktop / f"{shortcut_base()}.lnk"


def find_source_dir() -> Path | None:
    """Find the publish directory containing a known app exe."""
    cur = Path(__file__).resolve().parent
    candidates = [
        cur,  # when extracted inside a portable zip
        cur / "publish",
        cur.parent / "video-piper" / "publish-advanced",
        cur.parent / "video-piper" / "publish-simple",
        cur.parent / "video-piper" / "publish",
    ]
    resolved = [c.resolve() for c in candidates]
    if _app_forced:
        for candidate in resolved:
            if (candidate / app_exe()).is_file():
                return candidate
        return None
    for candidate in resolved:
        for entry in KNOWN_APPS:
            if (candidate / entry[1]).is_file():
                _detect_app([candidate])
                return candidate
    return None


# --------------------------------------------------------------------------- #
# Windows Shortcuts & Registry (stdlib-only)
# --------------------------------------------------------------------------- #
def create_shortcut(target: Path, shortcut_path: Path, icon_path: Path | None = None, description: str = "") -> bool:
    """Create a Windows .lnk shortcut using WScript.Shell via PowerShell."""
    shortcut_path.parent.mkdir(parents=True, exist_ok=True)
    ps_lines = [
        "$ws = New-Object -ComObject WScript.Shell",
        f"$s = $ws.CreateShortcut('{str(shortcut_path)}')",
        f"$s.TargetPath = '{str(target)}'",
        f"$s.WorkingDirectory = '{str(target.parent)}'",
    ]
    if icon_path and icon_path.is_file():
        ps_lines.append(f"$s.IconLocation = '{str(icon_path)}'")
    if description:
        ps_lines.append(f"$s.Description = '{description}'")
    ps_lines.append("$s.Save()")

    cmd = ["powershell", "-NoProfile", "-NonInteractive", "-Command", "; ".join(ps_lines)]
    try:
        res = subprocess.run(cmd, capture_output=True, text=True, check=True)
        return shortcut_path.is_file()
    except Exception as ex:
        print(f"  Varning: Kunde inte skapa genväg ({shortcut_path.name}): {ex}", file=sys.stderr)
        return False


def register_uninstall(install_dir: Path, uninstall_cmd: str, icon_path: Path | None = None) -> bool:
    """Register the application in Windows Add/Remove Programs (HKCU)."""
    try:
        import winreg

        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, uninstall_reg_key()) as key:
            winreg.SetValueEx(key, "DisplayName", 0, winreg.REG_SZ, app_name())
            winreg.SetValueEx(key, "DisplayVersion", 0, winreg.REG_SZ, detect_version(install_dir))
            winreg.SetValueEx(key, "Publisher", 0, winreg.REG_SZ, app_name())
            winreg.SetValueEx(key, "InstallLocation", 0, winreg.REG_SZ, str(install_dir))
            winreg.SetValueEx(key, "UninstallString", 0, winreg.REG_SZ, uninstall_cmd)
            winreg.SetValueEx(key, "QuietUninstallString", 0, winreg.REG_SZ, f"{uninstall_cmd} --silent")
            winreg.SetValueEx(key, "URLInfoAbout", 0, winreg.REG_SZ, APP_URL)
            winreg.SetValueEx(key, "NoModify", 0, winreg.REG_DWORD, 1)
            winreg.SetValueEx(key, "NoRepair", 0, winreg.REG_DWORD, 1)

            if icon_path and icon_path.is_file():
                winreg.SetValueEx(key, "DisplayIcon", 0, winreg.REG_SZ, str(icon_path))
            else:
                exe = install_dir / app_exe()
                if exe.is_file():
                    winreg.SetValueEx(key, "DisplayIcon", 0, winreg.REG_SZ, str(exe))

            # Calculate estimated size in KB
            try:
                total_bytes = sum(f.stat().st_size for f in install_dir.rglob("*") if f.is_file())
                winreg.SetValueEx(key, "EstimatedSize", 0, winreg.REG_DWORD, total_bytes // 1024)
            except Exception:
                pass
        return True
    except Exception as ex:
        print(f"  Varning: Kunde inte registrera i Windows Registry: {ex}", file=sys.stderr)
        return False


def unregister_uninstall() -> None:
    """Remove from Windows Add/Remove Programs registry."""
    try:
        import winreg
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, uninstall_reg_key())
    except FileNotFoundError:
        pass
    except Exception as ex:
        print(f"  Varning: Registreringen kunde inte tas bort: {ex}", file=sys.stderr)


def is_app_running() -> bool:
    """Check if the app's exe is currently running."""
    try:
        exe = app_exe()
        res = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {exe}"], capture_output=True, text=True)
        return exe.lower() in res.stdout.lower()
    except Exception:
        return False


def kill_running_app() -> None:
    """Close any running instances of the app's exe."""
    try:
        subprocess.run(["taskkill", "/F", "/IM", app_exe()], capture_output=True, check=False)
    except Exception:
        pass


def _strip_zone_identifier(path: Path) -> bool:
    """Remove the NTFS Zone.Identifier (Mark-of-the-Web) ADS if present."""
    try:
        os.remove(f"{path}:Zone.Identifier")
        return True
    except OSError:
        return False


# Installation Workflow
# --------------------------------------------------------------------------- #
def install(
    source_dir: Path,
    target_dir: Path,
    create_desktop: bool = True,
    launch_after: bool = False,
    silent: bool = False,
) -> int:
    """Execute the installation."""
    _detect_app([source_dir, target_dir])
    if not silent:
        print("=========================================")
        print(f"  {app_name()} Installation v{detect_version(target_dir)}")
        print("=========================================")
        print(f"Källa:         {source_dir}")
        print(f"Målmapp:       {target_dir}")

    # Check if running
    if is_app_running():
        if not silent:
            print(f"\n{app_name()} körs just nu. Stänger programmet innan installation...")
        kill_running_app()

    target_dir.mkdir(parents=True, exist_ok=True)
    _strip_zone_identifier(target_dir)

    # Copy all files from publish directory
    if not silent:
        print("\nKopierar filer...")

    file_count = 0
    total_bytes = 0

    for root, dirs, files in os.walk(source_dir):
        rel_path = Path(root).relative_to(source_dir)
        dest_root = target_dir / rel_path
        dest_root.mkdir(parents=True, exist_ok=True)
        _strip_zone_identifier(dest_root)

        for f in files:
            src_file = Path(root) / f
            dest_file = dest_root / f
            try:
                shutil.copy2(src_file, dest_file)
                _strip_zone_identifier(dest_file)
                file_count += 1
                total_bytes += src_file.stat().st_size
            except Exception as ex:
                print(f"  Fel vid kopiering av {f}: {ex}", file=sys.stderr)

    if not silent:
        size_mb = total_bytes / (1024 * 1024)
        print(f"[OK] {file_count} filer installerade ({size_mb:.1f} MB).")

    # Locate icon
    target_exe = target_dir / app_exe()
    icon_path = target_dir / "icon.ico"
    if not icon_path.is_file():
        repo_icon = Path(__file__).resolve().parent / "app.ico"
        if repo_icon.is_file():
            shutil.copy2(repo_icon, icon_path)
            _strip_zone_identifier(icon_path)

    # Create uninstaller scripts inside target folder
    uninstall_py = target_dir / "uninstall.py"
    uninstall_cmd = target_dir / "uninstall.cmd"
    try:
        shutil.copy2(__file__, uninstall_py)
        _strip_zone_identifier(uninstall_py)
        with open(uninstall_cmd, "w", encoding="utf-8") as f:
            f.write(f'@echo off\r\n"{sys.executable}" "%~dp0uninstall.py" --uninstall %*\r\n')
        _strip_zone_identifier(uninstall_cmd)
    except Exception as ex:
        print(f"  Varning: Kunde inte skapa avinstallationsskript: {ex}", file=sys.stderr)
    # Create Shortcuts
    if not silent:
        print("\nSkapar genvägar...")

    start_menu = get_start_menu_shortcut_path()
    if create_shortcut(target_exe, start_menu, icon_path, description="Ladda ner YouTube-videor som MP3 eller MP4."):
        if not silent:
            print(f"[OK] Startmeny: {start_menu}")

    if create_desktop:
        desktop = get_desktop_shortcut_path()
        if create_shortcut(target_exe, desktop, icon_path, description=app_name()):
            if not silent:
                print(f"[OK] Skrivbord:  {desktop}")

    # Register in Windows Add/Remove Programs
    uninstall_exec = f'"{sys.executable}" "{uninstall_py}" --uninstall'
    if register_uninstall(target_dir, uninstall_exec, icon_path):
        if not silent:
            print("[OK] Registrerad i Windows Appar & Funktioner.")

    if not silent:
        print("\n=========================================")
        print("  Installationen är klar!")
        print("=========================================")
        print(f"Starta programmet från Startmenyn eller kör:")
        print(f"  {target_exe}\n")

    if launch_after:
        if not silent:
            print(f"Startar {app_name()}...")
        try:
            subprocess.Popen([str(target_exe)], cwd=str(target_dir))
        except Exception as ex:
            print(f"Kunde inte starta {app_name()}: {ex}", file=sys.stderr)

    return 0


# --------------------------------------------------------------------------- #
# Uninstallation Workflow
# --------------------------------------------------------------------------- #
def uninstall(target_dir: Path | None = None, silent: bool = False) -> int:
    """Execute clean uninstallation."""
    _detect_app([target_dir] if target_dir else None)
    if target_dir is None:
        # Determine from current script location if installed, or default
        script_dir = Path(__file__).resolve().parent
        if (script_dir / app_exe()).is_file():
            target_dir = script_dir
        else:
            target_dir = get_default_install_dir()

    if not silent:
        print("=========================================")
        print(f"  Avinstallera {app_name()}")
        print("=========================================")
        print(f"Målmapp: {target_dir}")

    # Check if running
    if is_app_running():
        if not silent:
            print(f"\n{app_name()} körs just nu. Stänger programmet...")
        kill_running_app()

    # 1. Remove shortcuts
    start_menu = get_start_menu_shortcut_path()
    if start_menu.is_file():
        try:
            start_menu.unlink()
            if not silent:
                print("[OK] Tog bort Startmeny-genväg.")
        except Exception as ex:
            print(f"  Kunde inte ta bort {start_menu}: {ex}", file=sys.stderr)

    desktop = get_desktop_shortcut_path()
    if desktop.is_file():
        try:
            desktop.unlink()
            if not silent:
                print("[OK] Tog bort Skrivbords-genväg.")
        except Exception as ex:
            print(f"  Kunde inte ta bort {desktop}: {ex}", file=sys.stderr)

    # 2. Unregister from Windows Registry
    unregister_uninstall()
    if not silent:
        print("[OK] Avregistrerad från Windows Appar & Funktioner.")

    # 3. Remove application files
    # Note: If running uninstall.py from inside target_dir, Python locks the running script file.
    # We delete everything except this script, then schedule directory cleanup via cmd.
    if target_dir.is_dir():
        this_file = Path(__file__).resolve()
        for item in target_dir.iterdir():
            if item == this_file:
                continue
            try:
                if item.is_dir():
                    shutil.rmtree(item, ignore_errors=True)
                else:
                    item.unlink()
            except Exception:
                pass

        if not silent:
            print("[OK] Programfiler raderade.")

        # Self-delete remaining directory asynchronously after exit
        try:
            cleanup_cmd = f'cmd /c ping 127.0.0.1 -n 2 > nul & rmdir /s /q "{str(target_dir)}"'
            subprocess.Popen(cleanup_cmd, shell=True)
        except Exception:
            pass

    if not silent:
        print("\n=========================================")
        print(f"  {app_name()} har avinstallerats.")
        print("  Dina nedladdade musikfiler i biblioteket har sparats.")
        print("=========================================\n")

    return 0


# --------------------------------------------------------------------------- #
# Main Entry Point
# --------------------------------------------------------------------------- #
def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="install.py",
        description="Installer and uninstaller for Video Piper (Simple or Advanced) on Windows.",
    )
    parser.add_argument(
        "--app",
        choices=["simple", "advanced"],
        default=None,
        help="Force a specific app identity (default: auto-detect from the exe in the source dir).",
    )
    parser.add_argument(
        "--dir", "-d",
        type=Path,
        default=None,
        help=f"Target installation directory (default: {get_default_install_dir()}).",
    )
    parser.add_argument(
        "--source", "-s",
        type=Path,
        default=None,
        help="Source directory containing the app exe (auto-detected if omitted).",
    )
    parser.add_argument(
        "--no-desktop",
        action="store_true",
        help="Do not create a Desktop shortcut.",
    )
    parser.add_argument(
        "--launch", "-l",
        action="store_true",
        help="Launch the app immediately after installation.",
    )
    parser.add_argument(
        "--silent",
        action="store_true",
        help="Run non-interactively with default options.",
    )
    parser.add_argument(
        "--uninstall", "-u",
        action="store_true",
        help="Uninstall the app from this computer.",
    )

    args = parser.parse_args(argv if argv is not None else sys.argv[1:])

    if args.app:
        global _app, _app_forced
        matched = next((e for e in KNOWN_APPS if e[0] == args.app), None)
        if matched is None:
            print(f"Fel: Okänt --app-värde: {args.app}", file=sys.stderr)
            return 1
        _app = matched
        _app_forced = True

    if sys.platform != "win32":
        print(f"Fel: {app_name()} installationsskript stöder endast Windows.", file=sys.stderr)
        return 1

    if args.uninstall:
        return uninstall(target_dir=args.dir, silent=args.silent)

    # Installation mode
    source_dir = args.source or find_source_dir()
    if source_dir:
        _detect_app([source_dir])
    if not source_dir or not (source_dir / app_exe()).is_file():
        # Attempt to publish if inside git repository
        repo_root = Path(__file__).resolve().parent.parent
        sln = repo_root / "video-piper" / "VideoPiper.sln"
        if sln.is_file():
            print("Bygger fristående version (dotnet publish)...")
            publish_dir = repo_root / "video-piper" / f"publish-{app_key()}"
            proj = (
                repo_root / "video-piper" / "VideoPiper.Simple" / "VideoPiper.Simple.csproj"
                if app_key() == "simple"
                else repo_root / "video-piper" / "VideoPiper" / "VideoPiper.csproj"
            )
            cmd = [
                "dotnet", "publish", str(proj),
                "-f", "net10.0-windows10.0.26100",
                "-c", "Release",
                "-r", "win-x64",
                "--self-contained", "true",
                "-o", str(publish_dir),
            ]
            rc = subprocess.call(cmd)
            if rc == 0 and (publish_dir / app_exe()).is_file():
                source_dir = publish_dir

    if not source_dir or not (source_dir / app_exe()).is_file():
        print(
            f"Fel: Hittade inte källfilerna ({app_exe()}).\n"
            "Kör `vpp publish --self-contained` eller ange `--source <katalog>`.",
            file=sys.stderr,
        )
        return 1

    target_dir = args.dir or get_default_install_dir()
    create_desktop = not args.no_desktop

    # Interactive confirmation when not silent
    if not args.silent and sys.stdin.isatty():
        print("=========================================")
        print(f"  {app_name()} Installationsprogram")
        print("=========================================")
        print(f"Installationsmapp: [{target_dir}]")
        custom_dir = input("Tryck Enter för att använda standardmappen, eller ange ny sökväg: ").strip()
        if custom_dir:
            target_dir = Path(custom_dir)

        resp = input("Skapa genväg på skrivbordet? [J/n]: ").strip().lower()
        if resp in ("n", "nej", "no"):
            create_desktop = False

        resp_launch = input(f"Starta {app_name()} efter installationen? [J/n]: ").strip().lower()
        if resp_launch not in ("n", "nej", "no"):
            args.launch = True

    return install(
        source_dir=source_dir,
        target_dir=target_dir,
        create_desktop=create_desktop,
        launch_after=args.launch,
        silent=args.silent,
    )


if __name__ == "__main__":
    raise SystemExit(main())
