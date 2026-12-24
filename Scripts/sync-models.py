"""Copy the model catalog of the AI service into the plugin and onto the website.

The source is AVAILABLE_MODELS in docker-ai-service/app/main.py. Run this after every change there:

    python3 Scripts/sync-models.py            # write both copies
    python3 Scripts/sync-models.py --check    # only report whether they are up to date
"""
import ast
import html
import json
import sys
from pathlib import Path

CATALOG = "docker-ai-service/app/main.py"
EMBEDDED = "Resources/models-fallback.json"  # the plugin shows it while the service is unreachable
PAGE = "site/models.html"
START, END = "<!-- models:start (written by Scripts/sync-models.py) -->", "<!-- models:end -->"

SECTIONS = {
    "realesrgan": "Real-ESRGAN",
    "fast": "Fast (OpenCV)",
    "quality": "Quality (OpenCV)",
    "nextgen": "Newer architectures (SPAN, SwinIR, OmniSR, RealPLKSR, RGT)",
    "video-fast": "Fast video models",
    "video-quality": "Video models with more detail",
    "film-restore": "Film restoration",
    "anime": "Anime",
    "vulkan": "Vulkan (docker7-vulkan image)",
    "face_restore": "Face restoration",
    "object-detection": "Object detection for playback masking",
}


def _literal(node):
    """Values the service only knows while it runs (NCNN_AVAILABLE) count as available."""
    if isinstance(node, ast.Dict):
        return {_literal(k): _literal(v) for k, v in zip(node.keys, node.values)}
    try:
        return ast.literal_eval(node)
    except ValueError:
        return True


def read_catalog(repo):
    # Parsed, not imported: the service module needs FastAPI, OpenCV and ONNX Runtime.
    for node in ast.parse((repo / CATALOG).read_text(encoding="utf-8")).body:
        target = node.targets[0] if isinstance(node, ast.Assign) else getattr(node, "target", None)
        if isinstance(target, ast.Name) and target.id == "AVAILABLE_MODELS":
            return [{"id": key, **info} for key, info in _literal(node.value).items()]
    raise SystemExit(f"AVAILABLE_MODELS not found in {CATALOG}")


def _embedded(models):
    entries = [{
        "id": m["id"],
        "name": m["name"],
        "description": m.get("description", "")[:200],
        "scale": [m["scale"]],
        "category": m["category"],
        "type": m["type"],
        "license": m.get("license", ""),
        "available": bool(m.get("available", True)),
        "downloaded": False,
        "loaded": False,
    } for m in models]
    return json.dumps({
        "notice": "Written by Scripts/sync-models.py from docker-ai-service/app/main.py. Do not edit.",
        "total": len(entries),
        "models": entries,
    }, indent=2) + "\n"


def _table(title, models):
    rows = "".join(
        f'      <tr><td><code>{m["id"]}</code></td>'
        f'<td>{str(m["scale"]) + "×" if m["scale"] and m["category"] != "face_restore" else "–"}</td>'
        f'<td>{html.escape(m.get("license") or "not stated")}</td>'
        f'<td style="font-size: 0.85em; color: var(--text-dim);">{html.escape(m.get("description", ""), quote=False)}</td></tr>\n'
        for m in models)
    return (f"  <h2>{title} <small>({len(models)})</small></h2>\n"
            "  <table>\n    <thead><tr><th>Model</th><th>Scale</th><th>License</th><th>Description</th></tr></thead>\n"
            f"    <tbody>\n{rows}    </tbody>\n  </table>\n")


def _page(old, models):
    unknown = {m["category"] for m in models} - SECTIONS.keys()
    if unknown:
        raise SystemExit(f"give these categories a heading in SECTIONS: {sorted(unknown)}")
    head, rest = old.split(START)
    tables = "\n".join(_table(title, [m for m in models if m["category"] == category])
                       for category, title in SECTIONS.items() if any(m["category"] == category for m in models))
    lead = (f'  <p class="lead" style="color: var(--text-dim);">{len(models)} models. None is part of the Docker image: '
            "the service downloads a model when you first use it.</p>\n\n")
    return head + START + "\n" + lead + tables + "  " + END + rest.split(END)[1]


def _copies(repo):
    models = read_catalog(repo)
    return {EMBEDDED: _embedded(models), PAGE: _page((repo / PAGE).read_text(encoding="utf-8"), models)}


def outdated(repo):
    return [name for name, text in _copies(repo).items() if (repo / name).read_text(encoding="utf-8") != text]


def write(repo):
    for name, text in _copies(repo).items():
        (repo / name).write_text(text, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    root = Path(__file__).parents[1]
    late = outdated(root)
    if "--check" not in sys.argv[1:]:
        write(root)
        print("updated: " + (", ".join(late) or "nothing, both copies were up to date"))
    elif late:
        raise SystemExit(f"{', '.join(late)}: not up to date. Run python3 Scripts/sync-models.py")
