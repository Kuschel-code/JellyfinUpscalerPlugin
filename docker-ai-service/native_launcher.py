"""Install and run the local Jellyfin AI service without system-wide changes."""

import argparse
import json
import os
from pathlib import Path
import platform
import re
import secrets
import stat
import subprocess
import sys
import tempfile

SERVICE = Path(__file__).resolve().parent
PROVIDERS = {
    "cpu": "CPUExecutionProvider",
    "coreml": "CoreMLExecutionProvider,CPUExecutionProvider",
    "directml": "DmlExecutionProvider,CPUExecutionProvider",
}


def data_root():
    base = os.environ.get("JELLYFIN_UPSCALER_DATA_DIR")
    if not base:
        if sys.platform == "win32":
            base = os.environ["LOCALAPPDATA"]
        elif sys.platform == "darwin":
            base = Path.home() / "Library" / "Application Support"
        else:
            base = os.environ.get("XDG_DATA_HOME") or Path.home() / ".local" / "share"
    if not Path(base).is_absolute():
        raise ValueError("The native data directory must be absolute.")
    return Path(base) / "JellyfinUpscaler"


def backend_for(requested):
    machine = platform.machine().lower()
    apple = sys.platform == "darwin" and machine == "arm64"
    if requested == "coreml" and not apple:
        raise ValueError("CoreML requires native arm64 Python on macOS.")
    if requested == "directml" and not (
        sys.platform == "win32" and machine in ("amd64", "x86_64") and sys.maxsize > 2**32
    ):
        raise ValueError("DirectML requires x64 Windows and 64-bit Python.")
    return requested or ("coreml" if apple else "cpu")


def private_path(path, *, directory):
    info = path.lstat()
    right_type = stat.S_ISDIR(info.st_mode) if directory else stat.S_ISREG(info.st_mode)
    if not right_type or (not directory and info.st_nlink != 1) or (
        getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    ):
        raise ValueError(f"Expected a private local {'directory' if directory else 'file'} at {path}")
    if os.name == "nt":
        # Use the account SID, independent of OS language and domain naming.
        script = r"""
$ErrorActionPreference = 'Stop'
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$item = Get-Item -LiteralPath $env:JELLYFIN_PRIVATE_PATH -Force
$acl = $item.GetAccessControl()
$owner = $acl.GetOwner([Security.Principal.SecurityIdentifier])
if ($owner.Value -ne $sid.Value) {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if ($owner.Value -ne 'S-1-5-32-544' -or -not $principal.IsInRole($owner)) { throw 'Unexpected owner' }
}
$acl.SetAccessRuleProtection($true, $false)
foreach ($rule in @($acl.Access)) { $acl.RemoveAccessRuleSpecific($rule) }
$flags = if ($item.PSIsContainer) { 'ContainerInherit,ObjectInherit' } else { 'None' }
$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    $sid, 'FullControl', $flags, 'None', 'Allow'))
$item.SetAccessControl($acl)
"""
        powershell = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
        subprocess.run([powershell, "-NoProfile", "-NonInteractive", "-Command", script],
                       env=dict(os.environ, JELLYFIN_PRIVATE_PATH=str(path)), check=True)
    else:
        if info.st_uid != os.getuid():
            raise ValueError(f"Unexpected owner for {path}")
        path.chmod(0o700 if directory else 0o600)


def prepare(root, create):
    for directory in (root, root / "config", root / "models", root / "cache"):
        if create:
            directory.mkdir(mode=0o700, parents=True, exist_ok=True)
        private_path(directory, directory=True)
    token_file = root / "config" / "api-token"
    if create:
        try:
            fd = os.open(token_file, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
            with os.fdopen(fd, "w", encoding="ascii") as output:
                output.write(secrets.token_hex(32) + "\n")
        except FileExistsError:
            pass
    private_path(token_file, directory=False)
    token = token_file.read_text(encoding="ascii").strip()
    if not re.fullmatch(r"[a-f0-9]{64}", token):
        raise ValueError(f"Invalid native bootstrap token. Restore the original file at {token_file}.")
    return token


def native_version():
    override = os.environ.get("APP_VERSION", "").strip()
    if override:
        return override
    try:
        meta = json.loads((SERVICE.parent / "meta.json").read_text(encoding="utf-8-sig"))
        version = meta.get("version") if isinstance(meta, dict) else None
        if isinstance(version, str) and re.fullmatch(r"[0-9]+(?:\.[0-9]+){3}", version):
            return version
    except (OSError, ValueError):
        pass
    return "0.0.0-dev"


def environment(root, backend, token):
    return dict(os.environ, APP_VERSION=native_version(), API_TOKEN=token, USE_GPU="false" if backend == "cpu" else "true",
                ONNX_PROVIDERS=PROVIDERS[backend], STATIC_DIR=str(SERVICE / "static"),
                CONFIG_DIR=str(root / "config"), MODELS_DIR=str(root / "models"),
                CACHE_DIR=str(root / "cache"))


def install(root, backend, python):
    package = "onnxruntime-directml>=1.20,<2" if backend == "directml" else "onnxruntime>=1.20,<2"
    subprocess.run([sys.executable, "-I", "-m", "venv", str(python.parent.parent)], check=True)
    subprocess.run([python, "-I", "-m", "pip", "install", "--only-binary=:all:",
                    "-r", SERVICE / "requirements-native.txt", package], check=True)
    subprocess.run([python, "-I", "-m", "pip", "check"], check=True)
    subprocess.run([python, "-I", SERVICE / "native_launcher.py", "--check", "--backend", backend], check=True)
    # A failed switch must leave the previous working runtime selected.
    with tempfile.NamedTemporaryFile(mode="w", dir=root, delete=False) as choice:
        choice.write(backend)
    os.replace(choice.name, root / "backend")
    print(f"Installed {backend}. Token file: {root / 'config' / 'api-token'}")
    prefix = "& " if os.name == "nt" else ""
    print(f'Start with: {prefix}"{sys.executable}" -I "{SERVICE / "native_launcher.py"}"')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", nargs="?", choices=("install", "run"), default="run")
    parser.add_argument("--backend", choices=tuple(PROVIDERS))
    parser.add_argument("--port", type=int, default=5000)
    parser.add_argument("--check", action="store_true", help="Check imports and provider availability, then exit.")
    args = parser.parse_args()
    if sys.version_info < (3, 11):
        parser.error("Use Python 3.11 or newer. Python 3.12 is recommended.")
    if not 1 <= args.port <= 65535:
        parser.error("Port must be between 1 and 65535.")
    os.umask(0o077)
    root = data_root()
    installing = args.command == "install"
    requested = args.backend
    if not installing and not requested:
        requested = (root / "backend").read_text(encoding="ascii").strip()
        if requested not in PROVIDERS:
            raise ValueError("Invalid runtime selection. Rerun the installer.")
    backend = backend_for(requested)
    venv = root / f"venv-{backend}-{sys.version_info.major}.{sys.version_info.minor}"
    python = venv / ("Scripts/python.exe" if os.name == "nt" else "bin/python")
    if installing:
        prepare(root, True)
        if os.path.lexists(venv):
            private_path(venv, directory=True)
        install(root, backend, python)
        return
    if Path(sys.prefix).resolve() != venv.resolve():
        if not python.is_file():
            raise ValueError("Rerun the installer for this Python version and backend.")
        command = [str(python), "-I", str(SERVICE / "native_launcher.py"), *sys.argv[1:]]
        if os.name == "nt":
            raise SystemExit(subprocess.call(command))
        os.execv(python, command)

    os.environ.update(environment(root, backend, prepare(root, False)))
    sys.path.insert(0, str(SERVICE))
    import cv2
    import onnxruntime as ort
    import uvicorn
    from app.main import app

    missing = set(PROVIDERS[backend].split(",")) - set(ort.get_available_providers())
    if missing:
        raise ValueError(f"Missing providers: {sorted(missing)}. Rerun the installer or choose CPU.")
    if not hasattr(cv2, "dnn_superres"):
        raise ValueError("OpenCV DNN Super Resolution is missing. Rerun the installer.")
    if args.check:
        print(f"Native check passed ({backend}). Available providers: {ort.get_available_providers()}")
        return
    uvicorn.run(app, host="127.0.0.1", port=args.port, workers=1)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError, ImportError) as error:
        sys.exit(f"Native setup failed: {error}")
