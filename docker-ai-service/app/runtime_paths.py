"""Resolve writable service data independently of the current working directory."""
import os
import platform
from pathlib import Path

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
