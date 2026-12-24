# AI service for the Jellyfin AI Upscaler plugin

The plugin runs in Jellyfin, the AI models run in this container. It upscales single frames over HTTP and does not need Jellyfin or .NET itself.

[Project website](https://kuschel-code.github.io/JellyfinUpscalerPlugin/) · [GitHub](https://github.com/Kuschel-code/JellyfinUpscalerPlugin) · [Docker Hub](https://hub.docker.com/r/kuscheltier/jellyfin-ai-upscaler)

## Images

| Hardware | Tag | Version pin | Architectures |
|---|---|---|---|
| NVIDIA (CUDA) | `docker7` | `v1.8.3.43` | amd64 |
| Intel Arc, Iris, UHD and HD Graphics (OpenVINO) | `docker7-intel` | `v1.8.3.43-intel` | amd64 |
| AMD Radeon RX 6000 and newer (ROCm) | `docker7-amd` | `v1.8.3.43-amd` | amd64 |
| Older AMD cards and other GPUs with a Vulkan driver (ncnn) | `docker7-vulkan` | `v1.8.3.43-vulkan` | amd64, arm64 |
| No GPU | `docker7-cpu` | `v1.8.3.43-cpu` | amd64, arm64 |
| Apple Silicon. Docker cannot use the Apple GPU, so this runs on the CPU | `docker7-apple` | `v1.8.3.43-apple` | amd64, arm64 |
| No GPU, also converts `.pth` models to ONNX | `docker7-converter` | `v1.8.3.43-converter` | amd64 |

All tags belong to `kuscheltier/jellyfin-ai-upscaler`. Tags that start with `rc-` are test builds.

## Start

The plugin and the service share a secret. Create it once:

```bash
echo "API_TOKEN=$(openssl rand -hex 32)" > upscaler.env
```

**With Compose:** download [docker-compose.yml](docker-compose.yml), follow the three steps at its top. It covers every GPU. TrueNAS has [its own file](truenas/docker-compose.truenas.yml).

**With a single command**, here for a machine without GPU:

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7-cpu
```

For a GPU, change the tag and add its line after `--restart`:

| GPU | Tag | Extra line |
|---|---|---|
| NVIDIA, with the [Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) on the host | `docker7` | `--gpus all` |
| Intel or Vulkan | `docker7-intel` or `docker7-vulkan` | `--device=/dev/dri` |
| AMD (ROCm) | `docker7-amd` | `--device=/dev/kfd --device=/dev/dri` |

Then open Jellyfin → Dashboard → Plugins → AI Upscaler → Settings. Enter `http://<address of this machine>:5000` and the secret from `upscaler.env` as API token, and press **Test Connection**.

Keep the port inside your home network. The secret protects the service, but the connection is not encrypted.

### Users, groups and folders

Since 1.8.3.44 the container looks after this itself:

- It finds the group that owns the GPU. `group_add` is no longer needed and does no harm.
- The service runs as the owner of the folder mounted at `/app/models`, for example user 568 on TrueNAS. A folder that Docker created for root is handed to the service. `PUID` and `PGID` choose another user.
- The service itself never runs as root. If your setup requires the whole container to start without root, set `user: "<uid>:<gid>"`. Then the folder rights and the GPU's group are up to you again.

## Is the GPU used?

Load a model in the plugin, then open `http://<address>:5000/doctor`. It checks the GPU, the folders, the token and the loaded model, and names the fix for each problem.

- FSRCNN, ESPCN, LapSRN and EDSR always run on the CPU. Load an ONNX model such as `nomosuni-compact-x2`, in the Vulkan image an `ncnn-` model such as `ncnn-animevideo-x2`.
- **Intel:** graphics from Broadwell (5th generation) on work. Before Iris Xe they are about as fast as the CPU next to them.
- **AMD:** RX 6600 and 6700 need `-e HSA_OVERRIDE_GFX_VERSION=10.3.0`, RX 7600 needs `11.0.0`.
- **Proxmox:** in an unprivileged LXC pass the GPU as a device, `dev0: /dev/dri/renderD128,gid=<number>`, with the number from `getent group render` in the LXC. A plain `lxc.mount.entry` loses the group.
- **Windows 11 with Docker Desktop:** NVIDIA works as on Linux. For Intel use the profile `intel-wsl` in the Compose file.

## Settings

Set them with `-e NAME=value` or in the Compose file. All are optional except the token.

| Variable | Default | Meaning |
|---|---|---|
| `API_TOKEN` | none | Secret shared with the plugin. Without it every request is refused. `disable` turns the check off |
| `PUID`, `PGID` | owner of `/app/models` | User and group of the service |
| `USE_GPU` | by image | `false` forces the CPU |
| `GPU_DEVICE_ID` | `0` | Which GPU to use if there are several |
| `DEFAULT_MODEL` | none | Model to load at the start. The plugin loads what it needs by itself |
| `MAX_CONCURRENT_REQUESTS` | `4` | Frames processed at the same time |
| `ONNX_TILE_SIZE`, `NCNN_TILE_SIZE` | `512`, `200` | Smaller tiles need less GPU memory |
| `USE_FP16` | `auto` | Half precision on CUDA |
| `ONNX_PROVIDERS` | by image | Order of the ONNX Runtime providers |
| `SKIP_TENSORRT` | `true` | `false` only if you added the TensorRT libraries |
| `LOG_LEVEL` | `INFO` | `DEBUG` shows more |

## Update and go back

```bash
docker compose pull && docker compose up -d
```

Without Compose: `docker pull <image>`, `docker rm -f jellyfin-ai-upscaler`, then the start command again. Models and API keys stay in the two volumes. To go back, use a version pin such as `v1.8.3.43-intel` as tag.

## HTTP API

The plugin is the only client most people need. `http://<address>:5000/docs` lists all routes with their parameters. The most important ones:

| Route | Purpose |
|---|---|
| `GET /health` | Alive? Needs no token |
| `GET /doctor` | Checks the setup and names fixes |
| `GET /status` | Loaded model, GPU, reason for running on the CPU |
| `GET /models` | Model catalog |
| `POST /models/load` | Load a model, download it first if necessary |
| `POST /upscale` | Upscale one image |

## For maintainers

`docker-publish.yml` builds all seven images: first with `channel=candidate`, then, after a test, with `channel=release`. CI starts every image once with `Scripts/smoke-image.sh`.

MIT License
