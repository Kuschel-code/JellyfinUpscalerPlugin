"""Resolve writable service data independently of the current working directory."""
import os
import platform
from pathlib import Path
from typing import Optional

PACKAGE_ROOT = Path(__file__).resolve().parent.parent


def service_path(kind: str) -> Path:
    override = os.getenv(f"{kind.upper()}_DIR")
    if override:
        return Path(override).expanduser().resolve()
    # The images copy the Python package to /app/app and mount data under /app.
    if kind == "static" or PACKAGE_ROOT == Path("/app"):
        return PACKAGE_ROOT / kind
    if platform.system() == "Windows":
        base = Path(os.getenv("LOCALAPPDATA") or Path.home() / "AppData" / "Local")
    elif platform.system() == "Darwin":
        base = Path.home() / "Library" / ("Caches" if kind == "cache" else "Application Support")
    else:
        variable, default = {"config": ("XDG_CONFIG_HOME", ".config"),
                             "cache": ("XDG_CACHE_HOME", ".cache")}.get(kind, ("XDG_DATA_HOME", ".local/share"))
        base = Path(os.getenv(variable) or Path.home() / default)
    return base / "JellyfinUpscaler" / kind


def write_problem(folder: Path) -> Optional[tuple[str, str]]:
    """Why files cannot be saved in folder and what to do about it, None when they can.

    A folder that does not exist yet is created on first use, so its parent decides."""
    while not folder.exists() and folder != folder.parent:
        folder = folder.parent
    if os.access(folder, os.W_OK | os.X_OK):
        return None
    uid, gid = getattr(os, "geteuid", lambda: "?")(), getattr(os, "getegid", lambda: "?")()
    owner = folder.stat()
    return (f"The service (uid {uid}) may not write to {folder} (owner {owner.st_uid}:{owner.st_gid}).",
            f"On the host, give the folder to the service (`chown -R {uid}:{gid} <folder>`) or run the "
            f"container as its owner (compose: `user: \"{owner.st_uid}:{owner.st_gid}\"`). "
            "The volume must not be mounted read-only (`:ro`).")
