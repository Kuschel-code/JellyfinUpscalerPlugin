"""Read-only Actions reports. Only fixed text, validated refs and numbers enter Markdown."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import zipfile

REPO = "Kuschel-code/JellyfinUpscalerPlugin"
SITE = "https://kuschel-code.github.io/JellyfinUpscalerPlugin/"
ROOT = "https://github.com/" + REPO
ALPHA = re.compile(r"v(\d+\.\d+\.\d+\.\d+)-alpha\.(\d+)")
RUNTIME = {'JellyfinUpscalerPlugin.dll', 'FFMpegCore.dll', 'CliWrap.dll', 'Instances.dll',
           'SixLabors.ImageSharp.dll', 'System.IO.Hashing.dll', 'meta.json'}
FEEDS = ("manifest.json", "repository-jellyfin.json", "repository-simple.json")
TOPICS = [
    (r"rocm|radeon|amd|/dev/kfd", "AMD ROCm", "Check the image revision, ROCm version, render node and /dev/kfd."),
    (r"vulkan|ncnn", "Vulkan", "Check the selected hardware adapter and both ncnn model files."),
    (r"openvino|intel|/dev/dri", "Intel", "Compare the render node group ID with container groups and verify the OpenVINO target. HD/UHD Graphics 5xx-6xx need the 1.8.3.43 image or newer."),
    (r"directml|windows|wsl", "Windows", "Check whether the service is native or runs under WSL2. Verify the loaded ONNX provider."),
    (r"coreml|macos|apple silicon", "macOS", "Check for native arm64 Python. The Apple container runs on CPU."),
    (r"nvidia|cuda", "NVIDIA", "Verify the host driver, container device access and active CUDA provider."),
]


def api(path):
    return json.loads(subprocess.check_output(["gh", "api", f"repos/{REPO}/{path}"]))


def triage(issue, support):
    number = int(issue["number"])
    text = (issue["title"] + " " + (issue.get("body") or ""))[:20000].lower()
    matches = [(name, step) for pattern, name, step in TOPICS if re.search(pattern, text)]
    lines = [f"### [Issue #{number}]({ROOT}/issues/{number})"]
    if support:
        lines.append("Thanks for reporting this. Could you confirm the operating system, plugin version, exact service image or native build, and loaded model? Please remove tokens, paths and personal details.")
    else:
        lines.append("Reproduce on a test server with a synthetic SDR clip. Record the active provider before and after a model switch. Compare the CPU result to the intended backend.")
    lines.extend(f"- **{name}** — {step}" for name, step in matches)
    if not matches:
        lines.append("- Check whether the issue affects web playback, the library task or model import. Include expected and actual output.")
    lines.append(f"[Setup and troubleshooting]({SITE}troubleshooting.html)")
    return "\n\n".join(lines)


def source(path, ref):
    return subprocess.check_output(["gh", "api", f"repos/{REPO}/contents/{path}?ref={ref}",
                                    "-H", "Accept: application/vnd.github.raw+json"]).decode()


def check_sources(tag, version, meta):
    if json.loads(source("meta.json", tag)) != meta:
        raise ValueError("Bundle metadata differs from release tag")
    project = source("JellyfinUpscalerPlugin.csproj", tag)
    for field in ("Version", "AssemblyVersion", "FileVersion"):
        if f"<{field}>{version}</{field}>" not in project:
            raise ValueError(f"{field} differs from release tag")
    for file in ("player-integration", "sidebar-upscaler", "quick-menu"):
        if f"PLUGIN_VERSION = '{version}'" not in source(f"Configuration/{file}.js", tag):
            raise ValueError(f"Incorrect version in {file}")
    page = source("Configuration/configurationpage.html", tag)
    if f'upscaler-header-meta">{tag} ' not in page or f"config.PluginVersion = '{version}'" not in page:
        raise ValueError("Incorrect dashboard version")


def verify_alpha(row):
    tag = row["tag_name"]
    match = ALPHA.fullmatch(tag)
    if not match or row["draft"] or not row["prerelease"]:
        raise ValueError("Expected a published alpha")
    archive = f"JellyfinUpscalerPlugin-{tag}.zip"
    wanted = {archive, "SHA256SUMS.txt", "CHANGELOG-alpha.md"}
    if {a["name"] for a in row["assets"]} != wanted or any(a["size"] > 32*1024**2 for a in row["assets"]):
        raise ValueError("Unexpected release files")
    with tempfile.TemporaryDirectory() as work:
        subprocess.run(["gh", "release", "download", tag, "-R", REPO, "-D", work], check=True)
        path = Path(work) / archive
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        if (Path(work) / "SHA256SUMS.txt").read_text().split() != [digest, archive]:
            raise ValueError("ZIP checksum mismatch")
        with zipfile.ZipFile(path) as z:
            if len(z.namelist()) != len(RUNTIME) or set(z.namelist()) != RUNTIME or sum(f.file_size for f in z.infolist()) > 64*1024**2 or z.testzip():
                raise ValueError("Invalid runtime bundle")
            meta = json.loads(z.read("meta.json"))
            if meta["version"] != match[1] or tag not in meta["changelog"] or tag not in (Path(work) / "CHANGELOG-alpha.md").read_text():
                raise ValueError("Alpha version mismatch")
    check_sources(tag, match[1], meta)
    stable = api("releases/latest")["tag_name"]
    if not re.fullmatch(r"v\d+(?:\.\d+){3}", stable):
        raise ValueError("Unexpected stable tag")
    for name in FEEDS:
        feed = json.loads(subprocess.check_output(["gh", "api", f"repos/{REPO}/contents/{name}?ref=main", "-H", "Accept: application/vnd.github.raw+json"]))
        if feed[0]["versions"][0]["version"] != stable[1:]:
            raise ValueError(f"{name} has drifted from stable")
    return f"[{tag}]({ROOT}/releases/tag/{tag}) passed file, metadata and checksum checks. All three feeds still point to {stable}.\n\nSHA-256 `{digest}`"


def verify_stable(row):
    """What a user gets from the catalog: the ZIP behind all three feeds, checked end to end."""
    tag = row["tag_name"]
    if not re.fullmatch(r"v\d+(?:\.\d+){3}", tag) or row["draft"] or row["prerelease"]:
        raise ValueError("Expected a published stable release")
    entries = [json.loads(source(name, "main"))[0]["versions"][0] for name in FEEDS]
    if any(entry != entries[0] for entry in entries):
        raise ValueError("The three feeds differ")
    entry = entries[0]
    archive = entry["sourceUrl"].rsplit("/", 1)[-1]
    if entry["version"] != tag[1:] or entry["sourceUrl"] != f"{ROOT}/releases/download/{tag}/{archive}":
        raise ValueError("The feeds do not point to the latest stable release")
    with tempfile.TemporaryDirectory() as work:
        subprocess.run(["gh", "release", "download", tag, "-R", REPO, "-D", work, "-p", archive], check=True)
        path = Path(work) / archive
        # Jellyfin compares this MD5 before it installs the plugin.
        digest = hashlib.md5(path.read_bytes()).hexdigest()
        if digest != entry["checksum"].lower():
            raise ValueError("ZIP checksum differs from the feeds")
        with zipfile.ZipFile(path) as z:
            if sorted(z.namelist()) != sorted(RUNTIME) or z.testzip():
                raise ValueError("Invalid runtime bundle")
            meta = json.loads(z.read("meta.json"))
    if meta["version"] != tag[1:] or entry["targetAbi"] != meta["targetAbi"] + ".0" * (3 - meta["targetAbi"].count(".")):
        raise ValueError("Bundle metadata differs from the feeds")
    return f"[{tag}]({ROOT}/releases/tag/{tag}) passed. All three feeds offer this ZIP and its contents are complete.\n\nMD5 `{digest}`"


def report(role, issue=""):
    if role in ("Support Agent", "Bug Hunter"):
        if issue and not re.fullmatch(r"[1-9][0-9]{0,8}", issue):
            raise ValueError("Enter a public issue number")
        rows = [api("issues/" + issue)] if issue else api("issues?state=open&per_page=50")
        return "\n\n".join(triage(row, role == "Support Agent") for row in rows if "pull_request" not in row) or "No matching issues."
    if role == "Release Manager":
        rows = api("releases?per_page=100")
        current = max((r for r in rows if r["prerelease"] and not r["draft"] and ALPHA.fullmatch(r["tag_name"])),
                      key=lambda r: tuple(map(int, ALPHA.fullmatch(r["tag_name"])[1].split("."))))
        return "### Stable\n\n" + verify_stable(api("releases/latest")) + "\n\n### Alpha\n\n" + verify_alpha(current)
    if role not in ("Model Scout", "Compatibility Agent"):
        raise ValueError("Unknown role")
    workflow = "model-agent" if role == "Model Scout" else "compatibility"
    runs = api(f"actions/workflows/{workflow}.yml/runs?per_page=5")["workflow_runs"]
    if not runs:
        return "No runs recorded yet."
    lines = [f"[Start a new check]({ROOT}/actions/workflows/{workflow}.yml)"]
    for row in runs:
        run = int(row["id"])
        state = row["conclusion"] or row["status"]
        lines.append(f"- [Run {run}]({ROOT}/actions/runs/{run}) · {state}")
    if workflow == "compatibility":
        for job in api(f"actions/runs/{int(runs[0]['id'])}/jobs")["jobs"]:
            name = re.sub(r"[^a-zA-Z0-9 ._/-]", "", job["name"])
            lines.append(f"  - {name} · {job['conclusion'] or job['status']}")
    else:
        lines.append("Open the scan summary for source counts, hold reasons and benchmark gains. A completed scan may have no eligible model.")
    return "\n".join(lines)


if __name__ == "__main__":
    if len(sys.argv) == 2:
        tag = sys.argv[1]
        if not ALPHA.fullmatch(tag):
            raise ValueError("Expected an alpha tag")
        result = verify_alpha(api("releases/tags/" + tag))
        print(result)
        if os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as handle:
                handle.write("## Release Manager\n\n" + result + "\n")
        sys.exit(0)
    role = os.environ["ROLE"]
    summary = report(role, os.environ.get("ISSUE", "").strip())
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as handle:
        handle.write(f"## {role}\n\nRead-only report. Review before sharing.\n\n{summary}\n")
