#!/bin/bash
# Jellyfin AI Upscaler — container entrypoint
# Steps down from root, detects the GPU backend, prints a startup banner, warns on
# mismatches, then execs the CMD (uvicorn by default).
set -e

log() { printf '[entrypoint] %s\n' "$*"; }

# Docker starts this script as root. It looks up who owns the GPU and the data folders, then
# starts over as the unprivileged service user. `user:` in compose skips this step.
step_down() {
    local uid gid group groups folder as_service
    # A folder of the host belongs to someone (TrueNAS apps: 568), so work as them. Docker
    # creates a missing one for root; then the user of the image is the right one.
    read -r uid gid < <(stat -c '%u %g' /app/models)
    [ "$uid" != 0 ] || read -r uid gid < <(stat -c '%u %g' /app)
    uid="${PUID:-$uid}" gid="${PGID:-$gid}"
    case "$uid$gid" in
        *[!0-9]*) log "ERROR: PUID and PGID must be numbers, not '$uid' and '$gid'."; exit 1 ;;
    esac
    [ "$uid" != 0 ] || return 0

    # The host's group number is what counts: a name like `render` has another one in here (issue #90).
    groups="$gid"
    for group in $(id -G); do [ "$group" = 0 ] || groups+=",$group"; done
    for group in $(stat -c '%g' /dev/dri/renderD* /dev/kfd /dev/dxg 2>/dev/null); do groups+=",$group"; done
    groups="--groups=$groups"
    # 65534 is a group this container cannot name. Rootless Podman passes it on with
    # `--group-add keep-groups`, which only works as long as nobody sets the groups again.
    case "$groups," in *,65534,*) groups="--keep-groups" ;; esac

    as_service=(setpriv "--reuid=$uid" "--regid=$gid" "$groups")
    if ! "${as_service[@]}" true 2>/dev/null; then
        log "WARNING: this container may not switch to user $uid (cap_drop: ALL?). Add to compose: user: \"$uid:$gid\""
        return 0
    fi
    for folder in /app/models /app/config; do
        "${as_service[@]}" test -w "$folder" || chown -R "$uid:$gid" "$folder" || true
    done
    # GPU drivers keep a cache of compiled programs in the home folder.
    HOME="$(getent passwd "$uid" | cut -d: -f6)"
    "${as_service[@]}" test -w "$HOME" || HOME=/tmp
    export HOME
    exec "${as_service[@]}" bash "$0" "$@"
}
[ "$(id -u)" != 0 ] || step_down "$@"

detect_backend() {
    if command -v nvidia-smi >/dev/null 2>&1 && nvidia-smi -L >/dev/null 2>&1; then
        echo "nvidia"
        return
    fi
    if command -v rocm-smi >/dev/null 2>&1 && rocm-smi --showid >/dev/null 2>&1; then
        echo "rocm"
        return
    fi
    if [ -e /dev/dri/renderD128 ]; then
        if command -v vainfo >/dev/null 2>&1 && vainfo >/dev/null 2>&1; then
            echo "intel-vaapi"
            return
        fi
        echo "vulkan-or-intel"
        return
    fi
    # WSL2 / Docker Desktop on Windows exposes the GPU via /dev/dxg, not
    # /dev/dri/renderD128 (issue #66/#69). main.py already detects this since
    # v1.7.4 - keep the startup banner consistent with the real detection so it
    # doesn't print "Backend: cpu" (and fire a false GPU-missing warning) when an
    # Intel/AMD GPU is actually present through the DirectX bridge.
    if [ -e /dev/dxg ]; then
        echo "intel-wsl2"
        return
    fi
    echo "cpu"
}

# Issue #90: a render node that exists but cannot be opened makes OpenVINO/OpenCL report
# "Device GPU is not available" and the service silently runs on the CPU.
check_render_access() {
    local node denied="" gid
    for node in /dev/dri/renderD*; do
        [ -e "$node" ] || continue
        if [ -r "$node" ] && [ -w "$node" ]; then
            return 0
        fi
        denied="$node"
    done
    [ -n "$denied" ] || return 0
    gid="$(stat -c '%g' "$denied" 2>/dev/null || echo '?')"
    log "WARNING: $denied exists but this container user cannot open it (uid=$(id -u), groups=$(id -G))."
    if [ "$gid" = 65534 ]; then
        log "  The GPU came without a group (GID 65534), as in an unprivileged LXC. Proxmox: replace its"
        log "  lxc.mount.entry line by dev0: $denied,gid=<number from 'getent group render' in the LXC>"
        return 0
    fi
    log "  The device belongs to GID ${gid}. Remove 'user:' so that the container finds the group itself, or add"
    log "    compose:    group_add: [\"${gid}\"]"
    log "    docker run: --group-add ${gid}"
}

BACKEND="$(detect_backend || echo cpu)"
USE_GPU_VAL="${USE_GPU:-false}"

log "======================================================"
log " Jellyfin AI Upscaler"
log " Version:     ${APP_VERSION:-unknown}"
log " Commit:      ${APP_COMMIT:-unknown}"
log " Backend:     ${BACKEND}"
log " USE_GPU:     ${USE_GPU_VAL}"
log " Model:       ${DEFAULT_MODEL:-chosen by the plugin}"
log " Concurrency: ${MAX_CONCURRENT_REQUESTS:-4}"
log "======================================================"

if [ "${USE_GPU_VAL}" = "true" ] && [ "${BACKEND}" = "cpu" ]; then
    log "WARNING: USE_GPU=true but no GPU detected in the container."
    log "  - nvidia: pass --gpus all (or deploy.resources in compose)"
    log "  - amd/rocm: pass --device=/dev/kfd --device=/dev/dri"
    log "  - intel/vulkan: pass --device=/dev/dri"
    log "  Falling back to CPU inference (slow)."
fi

check_render_access

exec "$@"
