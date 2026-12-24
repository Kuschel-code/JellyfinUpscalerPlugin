#!/bin/bash
# Start an image of the AI service the way people do and check that it can work.
#
#   Scripts/smoke-image.sh <image>
#
# Two things go wrong on real servers and nowhere else: the folder for the models does not exist
# yet, so Docker creates it for root, and the GPU belongs to a group the image does not know.
set -euo pipefail

image="$1"
name="upscaler-smoke-$$"
work="$(mktemp -d)"
cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
    # the models folder belongs to the service user by now
    docker run --rm --user 0 --entrypoint rm -v "$work:/work" "$image" -rf /work/models >/dev/null 2>&1 || true
    [ ! -e "$work/gpu" ] || sudo -n rm -f "$work/gpu"
    rm -rf "$work"
}
trap cleanup EXIT

device=()
if sudo -n mknod -m 660 "$work/gpu" c 1 3 2>/dev/null; then
    sudo -n chgrp 4711 "$work/gpu"
    device=(--device "$work/gpu:/dev/dri/renderD128")
else
    echo "No sudo here: the GPU part is skipped."
fi

docker run -d --name "$name" -p 127.0.0.1:0:5000 -e API_TOKEN=disable \
    -v "$work/models:/app/models" "${device[@]}" "$image" >/dev/null
url="http://$(docker port "$name" 5000/tcp | head -1)"
for _ in $(seq 45); do
    if curl -sf "$url/health" >/dev/null; then break; fi
    sleep 2
done

URL="$url" UID_1="$(docker exec "$name" stat -c %u /proc/1)" GPU="${#device[@]}" python3 - <<'PY' || { docker logs "$name"; exit 1; }
import json
import os
import urllib.request


def get(path):
    with urllib.request.urlopen(os.environ["URL"] + path, timeout=60) as reply:
        return json.load(reply)


checks = {c["check"]: c for c in get("/doctor")["checks"]}
assert isinstance(get("/health").get("status"), str)
assert "current_model" in get("/status")
assert os.environ["UID_1"] != "0", "the service runs as root"
assert checks["storage"]["status"] == "ok", checks["storage"]
if os.environ["GPU"] != "0":
    assert checks["gpu_device_access"]["status"] == "ok", checks["gpu_device_access"]
print("The service runs as user", os.environ["UID_1"], "and can save models.")
PY
