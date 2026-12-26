"""The container's start script, run for real in small containers.

Docker starts it as root. It has to leave the service with what it needs and nothing more:
the group of the GPU and folders it can write to, without a group number or a PUID in the
start command.
"""
import os
import re
import shutil
import subprocess
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import pytest

SERVICE_DIR = Path(__file__).resolve().parent.parent
# The pinned base of the CPU image. For a run without network any local Debian/Ubuntu image will do.
IMAGE = os.getenv("ENTRYPOINT_TEST_IMAGE") or re.search(
    r"^FROM (\S+)", (SERVICE_DIR / "Dockerfile.cpu").read_text(encoding="utf-8"), re.M).group(1)

# GPUs as the host hands them over: the group is unknown to the image, nobody else may open them.
GPU = "mkdir -p /dev/dri; mknod -m 660 /dev/dri/renderD128 c 1 3; chgrp 4711 /dev/dri/renderD128;"
KFD = "mknod -m 660 /dev/kfd c 1 3; chgrp 4712 /dev/kfd;"
SAVE = "touch /app/models/m /app/config/t && echo saved"

# case -> what the service runs, what it prints, preparation as root, arguments of docker run
CASES = {
    "the service never runs as root":
        ("id -u; id -g; grep CapEff /proc/self/status | cut -f2", ["999", "999", "0" * 16]),
    "the GPU opens without a group number":
        ("id -u; echo x > /dev/dri/renderD128 && echo open", ["999", "open"], GPU),
    "the compute device of an AMD GPU opens too":
        ("id -u; echo x > /dev/kfd && echo x > /dev/dri/renderD128 && echo open", ["999", "open"], GPU + KFD),
    "a group from the start command is kept":
        ("id -u; id -G", ["999", "999 105"], "", ["--group-add", "105"]),
    # Rootless Podman shows the GPU's group as 65534 and passes it on with keep-groups.
    "groups the container cannot name are not dropped":
        ("id -u; grep Groups /proc/self/status | cut -f2", ["999", "0 4711 "],
         GPU + "chgrp 65534 /dev/dri/renderD128;", ["--group-add", "4711"]),
    # `-v /srv/ai/models:/app/models` with a new path: Docker creates the folder for root.
    "a folder that Docker created is handed to the service":
        (f"id -u; {SAVE}", ["999", "saved"], "chown root:root /app/models /app/config;"),
    # A TrueNAS dataset belongs to user 568, so the service works as 568.
    "a folder of the host keeps its owner":
        (f"id -u; id -g; {SAVE}; stat -c %u /app/models", ["568", "568", "saved", "568"],
         "chown 568:568 /app/models;"),
    "PUID and PGID win":
        (f"id -u; id -g; {SAVE}", ["1026", "100", "saved"], "", ["-e", "PUID=1026", "-e", "PGID=100"]),
    "a PUID that is no number stops the start":
        ("echo up", [], "", ["-e", "PUID=apps"]),
    "a fixed user is left alone":
        ("id -u", ["568"], "", ["--user", "568:568"]),
    "root on request does not loop":
        ("id -u", ["0"], "", ["-e", "PUID=0"]),
    "the service starts without the right to change users":
        ("echo up", ["up"], "", ["--cap-drop", "ALL"]),
    "a driver can write its cache":
        ('id -u; touch "$HOME/driver-cache" && echo ok', ["999", "ok"]),
    "a driver can write its cache as another user":
        ('id -u; touch "$HOME/driver-cache" && echo ok', ["568", "ok"], "", ["-e", "PUID=568", "-e", "PGID=568"]),
}


def start(service, _expected, setup="", args=()):
    """Start a container the way the images do. Returns what the service prints and everything else."""
    script = ("useradd -r -u 999 -U -d /app -s /usr/sbin/nologin appuser; "
              f"mkdir -p /app/models /app/config; chown -R appuser:appuser /app; {setup}"
              f"exec bash /entrypoint.sh bash -c '{service}'")
    run = subprocess.run(
        ["docker", "run", "--rm", "--network", "none", "-v", f"{SERVICE_DIR / 'entrypoint.sh'}:/entrypoint.sh:ro",
         *args, "--entrypoint", "timeout", IMAGE, "20", "bash", "-c", script], capture_output=True, text=True)
    return [line for line in run.stdout.splitlines() if not line.startswith("[entrypoint]")], run


@pytest.fixture(scope="module")
def results():
    if os.getenv("CI"):
        subprocess.run(["docker", "pull", "-q", IMAGE], check=True)
    elif not shutil.which("docker") or subprocess.run(
            ["docker", "image", "inspect", IMAGE], capture_output=True).returncode:
        pytest.skip(f"needs Docker and the image {IMAGE}")
    with ThreadPoolExecutor(4) as pool:
        yield dict(zip(CASES, pool.map(lambda case: start(*case), CASES.values())))


@pytest.mark.parametrize("name", CASES)
def test_start(results, name):
    printed, run = results[name]
    assert printed == CASES[name][1], run.stdout + run.stderr


@pytest.mark.parametrize("dockerfile", sorted(p.name for p in SERVICE_DIR.glob("Dockerfile*")))
def test_the_image_leaves_choosing_the_user_to_the_start_script(dockerfile):
    text = (SERVICE_DIR / dockerfile).read_text(encoding="utf-8")
    assert 'ENTRYPOINT ["/entrypoint.sh"]' in text
    # With a USER the script could neither open the GPU's group nor hand over a folder. The
    # OpenVINO base image sets one, so its last word has to be root.
    users = re.findall(r"^USER (\S+)", text, re.M)
    assert users[-1:] == (["root"] if "openvino/" in text else []), users
    # root runs the script on every start, so the service must not be able to change it
    assert not re.search(r"chown[^\n]*entrypoint", text)
