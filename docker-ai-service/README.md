# Jellyfin AI Upscaler 🚀

**AI-powered video/image upscaling service for Jellyfin** using neural networks like Real-ESRGAN, FSRCNN, EDSR, and more.

[![Docker Pulls](https://img.shields.io/docker/pulls/kuscheltier/jellyfin-ai-upscaler)](https://hub.docker.com/r/kuscheltier/jellyfin-ai-upscaler)
[![Docker Image Size](https://img.shields.io/docker/image-size/kuscheltier/jellyfin-ai-upscaler/latest)](https://hub.docker.com/r/kuscheltier/jellyfin-ai-upscaler)
[![GitHub](https://img.shields.io/github/stars/Kuschel-code/JellyfinUpscalerPlugin?style=social)](https://github.com/Kuschel-code/JellyfinUpscalerPlugin)

---

[Plugin release v1.8.3.43](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.43) (requires Jellyfin 12.0 or newer). The service itself does not depend on Jellyfin or .NET.

## New in the 1.8.3.43 images

- **GPU models are recommended from the start.** A fresh GPU server used to recommend FSRCNN, and FSRCNN always runs on the CPU.
- **Intel:** older graphics work again, from Broadwell to Comet Lake, Gemini Lake, Ice Lake and Jasper Lake (HD/UHD 5xx, 6xx). The image now contains Intel's separate driver for them. Without it OpenVINO only saw the CPU.
- **Vulkan:** the Real-ESRGAN ncnn models download on demand with a checksum check, including the new small video model `ncnn-animevideo-x2`. Tiles are smaller, and a tile that does not fit into GPU memory is retried at half the size.
- `realesrgan-x4-256` works for frames larger than 256x256.
- Half-precision (fp16) models no longer fall back to the CPU, and frame interpolation, face and detection models use OpenVINO on Intel.
- `/status` and `/doctor` say why a GPU is not used.

Tested on an Intel HD Graphics 530 with the Intel and Vulkan images. NVIDIA, AMD and Intel Arc were not tested on real hardware for this release.

## Docker tags

| Backend | Stable tag (1.8.3.43) | Version pin | Architectures |
|---|---|---|---|
| NVIDIA CUDA | `docker7` | `v1.8.3.43` | amd64 |
| AMD ROCm | `docker7-amd` | `v1.8.3.43-amd` | amd64 |
| Intel OpenVINO | `docker7-intel` | `v1.8.3.43-intel` | amd64 |
| Apple Docker (CPU) | `docker7-apple` | `v1.8.3.43-apple` | amd64, arm64 |
| Vulkan/ncnn | `docker7-vulkan` | `v1.8.3.43-vulkan` | amd64, arm64 |
| CPU | `docker7-cpu` | `v1.8.3.43-cpu` | amd64, arm64 |
| Converter (CPU + Torch/Spandrel) | `docker7-converter` | `v1.8.3.43-converter` | amd64 |

All tags belong to `kuscheltier/jellyfin-ai-upscaler`. To go back, use the previous images: `v1.8.3.35` with the same suffix, for example `v1.8.3.35-intel`. Tags that start with `rc-` are test builds.

## 🌟 Features

- **40+ AI Models** - Real-ESRGAN, SPAN, SwinIR, FSRCNN, ESPCN, LapSRN, EDSR, and more
- **NVIDIA GPU Support** - CUDA 12.8 by default; `SKIP_TENSORRT=true`. TensorRT needs explicit opt-in and compatible image libraries.
- **AMD GPU Support** - ROCm 7.2.4 base; actual acceleration depends on host drivers, device access and the loaded model.
- **Intel GPU Support** - OpenVINO 2025.4 acceleration (Arc, iGPU)
- **Apple Silicon** - Docker runs CPU inference. CoreML requires a native macOS installation.
- **Vulkan GPU Support** - ncnn for AMD pre-RDNA2, Intel iGPU, any Vulkan GPU. Only the `ncnn-*` models use the GPU in this image; all other models run on the CPU.
- **Web UI Dashboard** - Model management at port 5000
- **REST API** - Easy integration with `/upscale`, `/models`, `/benchmark`
- **Multi-scale** - 2x, 3x, 4x, 8x upscaling options

---

## ⚡ Quick Start

Create a private `.env` file containing `API_TOKEN=<your generated secret>` and use the same token in the Jellyfin plugin. Keep the file out of Git. These examples bind to localhost; for a remote Jellyfin host configure the intended private interface explicitly. Preserve `/app/config` along with models and cache during updates.

### 🟢 NVIDIA GPU

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --gpus all \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  kuscheltier/jellyfin-ai-upscaler:docker7
```

### 🔴 AMD GPU (ROCm)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --device=/dev/kfd --device=/dev/dri \
  --group-add <VIDEO_GID> --group-add <RENDER_GID> \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  kuscheltier/jellyfin-ai-upscaler:docker7-amd
```

> **AMD before v1.8.3.36:** older `docker7-amd` images never ran ONNX models on the GPU (no ROCm path in the service, and an ONNX Runtime built for a different ROCm than the image; issue #98). After a model is loaded, `GET /gpu-verify` must show `ROCMExecutionProvider` in `active_providers` and `using_gpu: true`; if not, `GET /status` → `gpu_unavailable_reason` says why. RX 6800/6900, RX 7700-7900 and RX 9000 work as is; other RDNA2 cards (RX 6600/6700) need `-e HSA_OVERRIDE_GFX_VERSION=10.3.0`, RX 7600 needs `11.0.0`.

> **GPU group IDs:** use the HOST's numeric GIDs (`stat -c '%g' /dev/kfd /dev/dri/renderD128` on the host), not the names `video`/`render`. `--group-add video` resolves the name *inside* the container, where it is a different GID, so the container cannot open the GPU and silently runs on the CPU. The same applies to the Vulkan image. The container's startup log and `GET /doctor` print the exact GID if the device cannot be opened.

### 🔵 Intel GPU (OpenVINO)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --device=/dev/dri \
  --group-add <RENDER_GID> \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  kuscheltier/jellyfin-ai-upscaler:docker7-intel
```

### 🍎 Apple Silicon (macOS)

```bash
# Docker (ARM64 optimized, CPU-mode)
docker run -d \
  --name jellyfin-ai-upscaler \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  kuscheltier/jellyfin-ai-upscaler:docker7-apple

# Native (recommended for best performance with CoreML)
pip install -r requirements-apple.txt
python -m uvicorn app.main:app --host 0.0.0.0 --port 5000
```

### 💻 CPU Only (Any Platform)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  -e USE_GPU=false \
  kuscheltier/jellyfin-ai-upscaler:docker7-cpu
```

**📱 Open:** http://localhost:5000

---

## 📦 Available Models

| Model | Type | Scale | Speed | Quality |
|-------|------|-------|-------|---------|
| **Real-ESRGAN x4** | ONNX | 4x | ⭐ | ⭐⭐⭐⭐⭐ |
| **Real-ESRGAN x4-256** | ONNX | 4x | ⭐⭐ | ⭐⭐⭐⭐⭐ |
| **EDSR x2/x3/x4** | OpenCV | 2-4x | ⭐⭐ | ⭐⭐⭐⭐ |
| **LapSRN x2/x4/x8** | OpenCV | 2-8x | ⭐⭐⭐ | ⭐⭐⭐ |
| **FSRCNN x2/x3/x4** | OpenCV | 2-4x | ⭐⭐⭐⭐ | ⭐⭐ |
| **ESPCN x2/x3/x4** | OpenCV | 2-4x | ⭐⭐⭐⭐⭐ | ⭐⭐ |

---

## 🔧 Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `USE_GPU` | `true` | Enable GPU acceleration |
| `DEFAULT_MODEL` | - | Auto-load model on startup |
| `MAX_CONCURRENT_REQUESTS` | `4` | Max parallel jobs |
| `LOG_LEVEL` | `INFO` | Logging verbosity |
| `SKIP_TENSORRT` | `true` | CUDA default; set false only with compatible TensorRT libraries |
| `API_TOKEN` | unset | Requests require configured authentication; use the same secret in the plugin |

---

## 🌐 API Endpoints

| Endpoint | Method | Description |
|----------|--------|-------------|
| `/` | GET | Web Dashboard |
| `/health` | GET | Health check |
| `/status` | GET | Service status + GPU info |
| `/hardware` | GET | GPU/CPU hardware info |
| `/models` | GET | List all models |
| `/models/download` | POST | Download a model |
| `/models/load` | POST | Load model into VRAM |
| `/upscale` | POST | Upscale an image |
| `/benchmark` | GET | Performance test |

---

## 🐳 Docker Compose

```yaml
services:
  ai-upscaler:
    image: kuscheltier/jellyfin-ai-upscaler:docker7
    container_name: jellyfin-ai-upscaler
    ports:
      - "127.0.0.1:5000:5000"
    volumes:
      - ai-models:/app/models
      - ai-cache:/app/cache
      - ai-config:/app/config
    env_file: .env
    environment:
      - SKIP_TENSORRT=true
    restart: unless-stopped
    mem_limit: 8g
    memswap_limit: 12g
    cpus: 4.0
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: 1
              capabilities: [gpu]

volumes:
  ai-models:
  ai-cache:
  ai-config:
```

---

## 🖥️ GPU Setup (NVIDIA)

**Requirements:** NVIDIA Driver + [nvidia-container-toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html)

```bash
# Verify GPU access
docker run --rm --gpus all nvidia/cuda:12.8.0-base-ubuntu24.04 nvidia-smi
```

---

## 🔷 Intel GPU Setup (OpenVINO)

Support for Intel iGPU and Arc discrete GPUs via OpenVINO 2025.4.

### Quick Start (Intel GPU)

```bash
# Build Intel version
docker build -f Dockerfile.intel --build-arg APP_VERSION=1.8.3.43 --build-arg APP_COMMIT="$(git rev-parse --short HEAD)" -t jellyfin-ai-upscaler:rc-intel .

# Run with Intel GPU access (replace 105 with: stat -c '%g' /dev/dri/renderD128 on the HOST)
docker run -d \
  --name jellyfin-ai-upscaler-intel \
  --device=/dev/dri \
  --group-add 105 \
  -p 127.0.0.1:5000:5000 \
  -v ai-models:/app/models \
  -v ai-cache:/app/cache \
  -v ai-config:/app/config \
  --env-file .env \
  jellyfin-ai-upscaler:rc-intel
```

**Requirements:**
- Intel integrated graphics from Broadwell (5th gen Core) on, or an Intel Arc GPU. Graphics before Iris Xe are slow: expect about the speed of the CPU next to them.
- Linux host with `/dev/dri` device access
- Intel GPU drivers installed on host
- The container user must be able to **open** `/dev/dri/renderD128`: pass the host's **numeric** render GID (`--group-add 105` / compose `group_add: ["105"]`, from `stat -c '%g' /dev/dri/renderD128`). `group_add: render` does **not** work - the name is resolved inside the container, where `render` is a different GID.

**GPU not used?** Symptom in `docker logs`: `[OpenVINO] Device GPU is not available` followed by `Falling back to ['CPUExecutionProvider']`. Check `GET /doctor` (`gpu_device_access`), `GET /status` (`gpu_unavailable_reason`) and the first lines of `docker logs` (the entrypoint prints the exact GID when the render node is not openable). Without GPU access the service runs on OpenVINO's CPU device and reports `using_gpu: false`.

---

## Controlled update and rollback

Before replacing an existing service, stop new jobs and save its Compose configuration, current image digest and recoverable copies of the model, cache and config volumes. Keep the previous image available. Select the same backend; use a published commit-specific candidate tag only on the test instance.

```bash
docker compose pull ai-upscaler
docker compose up -d --no-deps ai-upscaler
docker compose ps
```

Use the existing dashboard credentials to check `/health/detailed`, `/gpu-verify`, model loading and actual inference. Confirm the expected version and active provider. Then test the Jellyfin player for at least five minutes, retry/recovery, driver-upscaling guard and masking. A healthy container alone does not verify these player paths or GPU/HDR quality. Restore the saved image/configuration if acceptance fails.

For maintainers: dispatch `docker-publish.yml` on `main` with `push=true` and `channel=candidate`. It builds all seven variants. Test them, then run it again with `channel=release`. Plugin ZIP publication remains manual.

## 🔄 Automatic Updates (Watchtower)

Keep your AI Upscaler container automatically updated when a new version is pushed to Docker Hub:

```bash
# Run Watchtower to monitor and update containers
docker run -d \
  --name watchtower \
  -v /var/run/docker.sock:/var/run/docker.sock \
  containrrr/watchtower \
  --cleanup \
  --interval 21600 \
  jellyfin-ai-upscaler
```

**What it does:**
- Checks Docker Hub every 6 hours for new images
- Automatically pulls and restarts the container with the new version
- Cleans up old images to save disk space

**Via docker-compose:** See the Watchtower section in `docker-compose.yml`.

## 📱 Part of Jellyfin Upscaler Plugin

This Docker service works with the **Jellyfin AI Upscaler Plugin** for automatic video transcoding with AI upscaling.

🔗 **GitHub:** https://github.com/Kuschel-code/JellyfinUpscalerPlugin

---

## 📄 License

MIT License - Free for personal and commercial use.

---

**Made with ❤️ for the Jellyfin community**
