<h1 align="center">
  <img src="assets/upscaler-header.svg" width="100%" alt="AI Upscaler — real-time playback and library processing">
</h1>

<p align="center">
  Community plugin for <a href="https://jellyfin.org/"><img src="assets/jellyfin.svg" width="19" height="19" alt=""> <strong>Jellyfin 12</strong></a> · .NET 10<br>
  <sub><a href="#ai-assisted-development"><strong>AI-assisted development</strong></a> with Claude, ChatGPT and Codex</sub>
</p>

<p align="center">
  <a href="#download-statistics"><img alt="23,218 GitHub ZIP downloads" src="https://img.shields.io/badge/GitHub%20downloads-23%2C218-8054CB?style=flat-square&amp;logo=github&amp;labelColor=212940"></a>
  <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Kuschel-code/JellyfinUpscalerPlugin?style=flat-square&amp;label=Stars&amp;logo=github&amp;labelColor=212940&amp;color=7355C7"></a>
  <a href="https://hub.docker.com/r/kuscheltier/jellyfin-ai-upscaler"><img alt="Docker pulls" src="https://img.shields.io/docker/pulls/kuscheltier/jellyfin-ai-upscaler?style=flat-square&amp;logo=docker&amp;label=Docker%20pulls&amp;labelColor=212940&amp;color=087EA9"></a>
  <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/build.yml"><img alt="Build status on main" src="https://img.shields.io/github/actions/workflow/status/Kuschel-code/JellyfinUpscalerPlugin/build.yml?branch=main&amp;style=flat-square&amp;label=Build&amp;labelColor=212940"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/License-MIT-425481?style=flat-square&amp;labelColor=212940"></a>
</p>

<p align="center">
  <a href="https://kuschel-code.github.io/JellyfinUpscalerPlugin/"><strong>Project website &amp; Ask AI</strong></a> ·
  <a href="#installation">Installation</a> ·
  <a href="#ai-models">Models</a> ·
  <a href="#docker-image-tags">Hardware</a> ·
  <a href="#support">Support</a>
</p>

Enhance video while you watch in Jellyfin Web, or save a higher-resolution copy for your TV, phone or tablet. Library jobs keep the original file and write the new version alongside it.

> [!TIP]
> **Something not working?** [Paste your log on the website](https://kuschel-code.github.io/JellyfinUpscalerPlugin/). It names the cause, the log line that proves it and the steps to fix it, in English or German. You can also ask questions, by keyboard or microphone.

## Choose a release

<table>
  <tr><th align="left">Version</th><th align="left">Installation</th></tr>
  <tr>
    <td><strong>Latest version</strong><br><a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/latest">v1.8.3.43</a></td>
    <td><a href="#installation"><strong>Installation guide</strong></a> · <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/latest">Release notes</a><br>For everyday use on Jellyfin 12. Install it from the Jellyfin catalog to get updates.</td>
  </tr>
<!-- latest-plugin:start -->
  <tr>
    <td><strong>Alpha for testing</strong><br><a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.42-alpha.5">v1.8.3.42-alpha.5</a></td>
    <td><a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/download/v1.8.3.42-alpha.5/JellyfinUpscalerPlugin-v1.8.3.42-alpha.5.zip"><strong>Download ZIP</strong></a> · <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/download/v1.8.3.42-alpha.5/SHA256SUMS.txt">SHA‑256</a> · <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.42-alpha.5/CHANGELOG-alpha.md#install-on-a-test-server">Setup and rollback</a> · <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.42-alpha.5/README.md#ai-models">Models</a><br>Alpha 5 for test servers. Back up your settings before installing.</td>
  </tr>
<!-- latest-plugin:end -->
</table>

## Try Alpha 5

Use a **separate Jellyfin 12 test server**. The plugin ZIP and the AI service are separate downloads. The stable catalog is on **v1.8.3.43**. It is newer than Alpha 5, so Jellyfin offers it as an update; turn off automatic plugin updates to keep testing the alpha.

1. [Choose a setup](https://kuschel-code.github.io/JellyfinUpscalerPlugin/advisor.html) for the machines running Jellyfin and the AI service. For native Windows DirectML, Apple Silicon Core ML or Linux CPU, extract the [source archive](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/archive/refs/tags/v1.8.3.42-alpha.5.zip) and follow the [native guide](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.42-alpha.5/docker-ai-service/NATIVE.md).
2. For Docker, select **Alpha 5** in the [command generator](https://kuschel-code.github.io/JellyfinUpscalerPlugin/hardware.html#configurator). It uses separate `rc-v1.8.3.42` images, including AMD ROCm and Vulkan, and keeps test data separate. Apple Silicon containers use CPU.
3. Run the setup wizard, check the active provider and [compare two models on a short SDR clip](https://kuschel-code.github.io/JellyfinUpscalerPlugin/configuration.html#alpha-setup) before scheduling a library. See [measurements](https://kuschel-code.github.io/JellyfinUpscalerPlugin/lab.html) and [open reports](https://kuschel-code.github.io/JellyfinUpscalerPlugin/status.html#known-issues).

**Support and automation** · The [log analysis](https://kuschel-code.github.io/JellyfinUpscalerPlugin/) runs in your browser. Your log stays there until you choose to send an excerpt to the AI, and you see the filtered text first. [Five GitHub Actions reports](docs/ASSISTANTS.md) cover support, bug triage, model discovery, platform checks and release verification. They work on GitHub Free in this public repository. Optional Copilot profiles require access to a compatible client.

## What you can do

- **[Web playback](#player-integration)** — Switch between WebGL, Anime4K, WebGPU and server AI from the player menu.
- **[Library processing](#pre-upscaling-batch-processing)** — Schedule video upscaling for off-peak hours. Start with a small library to check quality and storage use.
- **[Artwork](#image-upscaling)** — Restore posters and backdrops with a separate scheduled task.
- **[Model selection](#ai-models)** — Choose a model for animation, film or restoration, or let Auto pick one for your hardware.

## Screenshots

A look at AI Upscaler v1.8.3.42-alpha.5 running in Jellyfin 12. These screenshots come from a test server using CPU inference and synthetic test media. Click any image to open it at full resolution.

<table>
  <tr>
    <td width="50%" valign="top"><strong>Dashboard</strong><br><a href="assets/screenshots/dashboard.png"><img src="assets/screenshots/dashboard.png" width="100%" alt="AI Upscaler dashboard with Auto mode, jobs and service status"></a><br><sub>Monitor processing and choose automatic or custom mode.</sub></td>
    <td width="50%" valign="top"><strong>Setup wizard</strong><br><a href="assets/screenshots/setup.png"><img src="assets/screenshots/setup.png" width="100%" alt="Setup wizard with service connection, CPU provider and model recommendation"></a><br><sub>Check connectivity and hardware, then find a suitable model.</sub></td>
  </tr>
  <tr>
    <td valign="top"><strong>Model catalog</strong><br><a href="assets/screenshots/models.png"><img src="assets/screenshots/models.png" width="100%" alt="Model catalog with model downloads, benchmarks and community imports"></a><br><sub>Browse, benchmark and import AI models.</sub></td>
    <td valign="top"><strong>Model comparison</strong><br><a href="assets/screenshots/comparison.png"><img src="assets/screenshots/comparison.png" width="100%" alt="Original test video frames displayed alongside FSRCNN x2 and StarSample V2 Lite results"></a><br><sub>Compare two models on the same short test clip.</sub></td>
  </tr>
</table>

## Installation

The plugin targets **Jellyfin 12.0 and .NET 10**. For browser-only processing, skip to [plugin installation](#step-2-install-the-jellyfin-plugin). For server AI, library jobs and artwork, start the Docker service first.

### Step 1: Start the Docker AI Service

The plugin and the service share a secret. Create it once and keep the file next to your other Docker files:

```bash
echo "API_TOKEN=$(openssl rand -hex 32)" > upscaler.env
```

Then start the image for your hardware. This one needs no GPU. Use a server address that Jellyfin can reach and keep port 5000 inside your home network.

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

<details>
<summary><strong>Commands for NVIDIA, Intel, AMD and Vulkan GPUs, and for the model converter</strong></summary>

**NVIDIA** (needs the [NVIDIA Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html))

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  --gpus all \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7
```

**Intel** (Arc, Iris, UHD and HD Graphics)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  --device=/dev/dri \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7-intel
```

**AMD** (Radeon RX 6000 and newer, ROCm)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  --device=/dev/kfd --device=/dev/dri \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7-amd
```

**Older AMD cards and other GPUs with a Vulkan driver**

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  --device=/dev/dri \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7-vulkan
```

**CPU with model converter** (turns `.pth` community models into ONNX)

```bash
docker run -d \
  --name jellyfin-ai-upscaler \
  --restart unless-stopped \
  -p 5000:5000 \
  --env-file upscaler.env \
  -v ai-models:/app/models \
  -v ai-config:/app/config \
  kuscheltier/jellyfin-ai-upscaler:docker7-converter
```

</details>

Prefer Compose? One [docker-compose.yml](docker-ai-service/docker-compose.yml) covers all of them, and [TrueNAS](docker-ai-service/truenas/docker-compose.truenas.yml) has its own file.

Verify that the service responds before connecting the plugin.

```bash
curl http://YOUR_SERVER_IP:5000/health
```

### Step 2: Install the Jellyfin Plugin

For the alpha, follow the [manual installation steps](#choose-a-release). For the stable release, add this repository to Jellyfin.

1. Open Jellyfin Dashboard → **Plugins** → **Repositories** → **Add**
2. Enter this repository URL:
   ```
   https://raw.githubusercontent.com/Kuschel-code/JellyfinUpscalerPlugin/main/repository-jellyfin.json
   ```
3. Go to **Catalog** → find **AI Upscaler** → click **Install**
4. **Restart Jellyfin** (required after any plugin install)
5. For server AI, go to **Dashboard → Plugins → AI Upscaler Plugin → Settings**. Set **AI Service URL** to `http://YOUR_SERVER_IP:5000` and **AI Service API Token** to the secret from `upscaler.env`, save and press **Test Connection**

### Step 3: Use the Player Button

After installation, play any video in a **web browser** (Chrome, Edge, Firefox). You will see an AI upscaler button (sparkle icon) in the player controls. Click it to access:
- Quick model selection across 12 categories (Real-ESRGAN, SPAN, SwinIR, DAT2, EDVR-M, RealBasicVSR, AnimeSR, APISR, EDSR, LapSRN, FSRCNN, ESPCN, ncnn-Vulkan)
- Scale factor (2x, 3x, 4x)
- Toggle upscaling on/off

> **Note:** The player button only works in web browsers. It does NOT appear in native Jellyfin apps (Windows, Android, iOS, TV).

> **Note (Docker users):** If the button doesn't appear immediately, visit the plugin config page once — this activates the player script for the current session.

### Step 4: Pre-Upscaling (Optional)

To batch-upscale your low-resolution content:
1. Go to **Dashboard → Scheduled Tasks → AI Upscaler**
2. "Scan & Upscale Library" runs automatically at 3 AM daily
3. Or click **Run** to start immediately
4. Configure resolution threshold in plugin settings (default: 1920x1080)

---

## Features

- **78 catalogued AI models**: Real-ESRGAN, SPAN, SwinIR, DAT2, EDVR-M, RealBasicVSR, AnimeSR, APISR, EDSR, FSRCNN, ESPCN, LapSRN (2x–8x)
- **OpenModelDB Importer (v1.8.3.8+)**: browse 660+ community entries from the config page or the `:5000` dashboard — sha256-pinned, ZIP-aware; the opt-in `docker7-converter` image converts `.pth` models to ONNX with output verification; installs land in the ★ Favorites card
- **Multi-Frame VSR**: 5-frame sliding window for temporal consistency (EDVR-M, RealBasicVSR, AnimeSR v2)
- **Auto-Model Selection**: Picks best model per video based on genre (anime/live-action), resolution, and mode
- **Real-Time Upscaling**: Honest tiers — WebGL (sharpen) · Anime4K (anime shader) · WebGPU AI (client GPU) · Server AI · Batch (best) — with auto-fallback
- **Pre-Upscaling**: Scheduled task batch-processes low-res videos overnight
- **Image Upscaling**: Scheduled task for posters, backdrops, thumbnails, logos, banners
- **Quality Metrics (PSNR/SSIM)**: Compare bicubic vs AI upscale quality with Gaussian-based SSIM (NEW in v1.5.5.4)
- **Face Enhancement (GFPGAN)**: Haar cascade detection → ONNX inference or bilateral filter fallback, soft elliptical blending (NEW in v1.5.5.4)
- **Film Grain Management**: NL-means denoising for removal, Gaussian noise for re-grain, configurable "both" mode (NEW in v1.5.5.4)
- **Camera-Style Video Filters**: 7 presets (Cinematic, Vintage, Vivid, Noir, Warm, Cool, HDR Pop) + full custom mode with brightness, contrast, saturation, gamma, sharpness, color temperature, vignette, film grain, denoise, and LUT color grading (NEW in v1.6.1)
- **Custom ONNX Model Upload**: Upload and validate custom ONNX models at runtime with NCHW shape validation
- **OpenAPI/Swagger Docs**: Togglable `/docs` and `/redoc` endpoints for API exploration
- **Model Fallback Chain**: Comma-separated models — tries next on failure (images + videos)
- **Priority Queue**: Pause/resume, priority 1-10, optional persistence across restarts
- **Prometheus Metrics**: `/metrics` endpoint with per-model jobs, failures, frames, timing
- **Circuit Breaker**: Auto-opens after consecutive failures, resets after timeout
- **Health Monitoring**: `/health/detailed` with GPU health, circuit breaker state, model info
- **Webhook Notifications**: HTTP POST on job complete/failure
- **Model Management**: Disk usage tracking, LRU cleanup of unused models
- **Docker Microservice**: AI runs isolated in a container (no DLL conflicts, ~1.6 MB plugin)
- **7 Image Variants**: NVIDIA CUDA (TensorRT opt-in), AMD ROCm, Intel OpenVINO, Vulkan/ncnn, Apple Silicon, CPU, CPU+Converter
- **Player Integration**: In-player button with quick settings menu, FPS overlay, keyboard shortcuts (Alt+U, Alt+M)
- **Web UI**: Model management at `http://YOUR_SERVER_IP:5000`

---

## AI Models

The catalog has 78 models, one of them an object detector. Some models need separately downloaded weights. Check the [service catalog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/models.html) before selecting a backend.

| Category | Models | Scale | Speed | Best For |
|----------|--------|-------|-------|----------|
| **Real-ESRGAN** | realesrgan-x4, x4-256, x2-plus, animevideo-x4 | 2-4x | Slow | Best overall quality |
| **SPAN** | span-x2, span-x4 | 2-4x | Fast | Real-time video |
| **SwinIR** | swinir-x4, swinir-small-x2/x4 | 2-4x | Medium | Photos & live-action |
| **APISR** | apisr-x3, apisr-anime-x2 | 2-3x | Medium | CVPR 2024, general & anime |
| **Video Real-Time** | clearreality-x4, nomosuni-compact-x2, lsdir-compact-x4 | 2-4x | Fast | Low-latency video |
| **Video Quality** | ultrasharp-v2-x4, nomos2-dat2-x4, nomos2-realplksr-x4 | 4x | Slow | Maximum detail |
| **Film Restoration** | fsdedither-x4, nomos8k-hat-x4 | 4x | Medium | DVD/VHS cleanup |
| **Anime** | anime-compact-x4 | 4x | Fast | Lightweight anime |
| **Multi-Frame VSR** | edvr-m-x4, realbasicvsr-x4, animesr-v2-x4 | 4x | Slow | Temporal consistency (5 frames) |
| **OpenCV Classic** | edsr-x2/x3/x4, lapsrn-x2/x4/x8, fsrcnn-x2/x3/x4, espcn-x2/x3/x4 | 2-8x | Fast-Medium | CPU-only, lightweight |
| **Vulkan/ncnn** | ncnn-animevideo-x2, ncnn-realesrgan-x4, ncnn-realesrgan-anime-x4 | 2-4x | Fast (x2), slow (x4) | AMD pre-RDNA2, Intel iGPU. Only in the Vulkan image |

The [community catalog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/models-import.html) lists ONNX downloads and PyTorch conversion candidates. PyTorch files require the optional converter image. Check the license and architecture before importing.

---

## Configuration

After installation, find settings under **Dashboard → Plugins → AI Upscaler Plugin**.

| Setting | Description |
|---------|-------------|
| **AI Service URL** | URL to Docker container (e.g., `http://192.168.1.100:5000`) |
| **Enable Plugin** | Global on/off switch |
| **AI Model** | Choose upscaling model (`auto` = intelligent selection per content) |
| **Scale Factor** | 2x, 3x, or 4x |
| **Min Resolution** | Threshold for scheduled task (default: 1920x1080) |
| **Model Fallback Chain** | Comma-separated fallback models (e.g., `realesrgan-x4,span-x4,edsr-x4`) |
| **Preferred Anime Model** | Model for anime content (empty = let the heuristic decide). A value here is treated as a deliberate override: it is exempt from the hardware cap and the scale logic |
| **Preferred Live-Action Model** | Model for live-action content (empty = let the heuristic decide). Same override semantics as above |
| **Enable Processing Queue** | Priority queue with pause/resume (default: true) |
| **Max Queue Size** | Maximum items in queue (default: 100) |
| **Pause Queue During Playback** | Pause processing when user is watching (default: true) |
| **Webhook URL** | HTTP POST notifications on job complete/failure |
| **Enable Health Monitoring** | Circuit breaker + health checks (default: true) |
| **Circuit Breaker Threshold** | Consecutive failures before circuit opens (default: 5) |
| **Model Disk Quota MB** | Max disk space for cached models (default: 2048) |
| **Enable Model Auto Cleanup** | LRU cleanup of unused models (default: true) |
| **Enable Quality Metrics** | Compute PSNR/SSIM scores after upscaling (default: true) |
| **Enable Face Enhancement** | Detect and enhance faces via GFPGAN ONNX or fallback (default: true) |
| **Face Enhance Strength** | Blend ratio 0.0–1.0 for face enhancement (default: 0.7) |
| **Enable Grain Management** | Film grain removal/re-addition pipeline (default: true) |
| **Grain Denoise Strength** | NL-means filter strength 1–30 (default: 5) |
| **Grain Re-add Intensity** | Gaussian noise sigma 0–50 for re-grain (default: 0) |
| **Enable Custom Model Upload** | Allow uploading custom ONNX models at runtime (default: true) |
| **Enable API Docs** | Toggle /docs and /redoc Swagger endpoints (default: true) |
| **Player Button** | Show/hide AI button in video player |
| **Real-Time Upscaling** | Enable/disable real-time enhancement during playback |
| **Output Codec** | Codec for upscaled videos: H.264, H.265, or copy |
| **MaxItemsPerScan** | Limit items per scan run (default: unlimited) |

---

## Docker Image Tags

The plugin and the AI service have separate release schedules. Check [Docker Hub tags](https://hub.docker.com/r/kuscheltier/jellyfin-ai-upscaler/tags) for availability and [image details](docs/DOCKER-IMAGES.md) for sizes and memory requirements.

| Tag | GPU | Use Case |
|-----|-----|----------|
| `:docker7` | NVIDIA CUDA 12.8 (TensorRT opt-in) | RTX 50/40/30/20, GTX 16/10 |
| `:docker7-amd` | AMD ROCm 7.2 | RX 9000, RX 7000, RX 6000 (RDNA2+) |
| `:docker7-intel` | Intel OpenVINO 2025.4 | Arc, Iris Xe, UHD/HD Graphics from the 5th generation on |
| `:docker7-apple` | ARM64 Optimized (multi-arch) | Apple M1–M5 (Docker=CPU, native=CoreML) |
| `:docker7-vulkan` | Vulkan (ncnn) | AMD pre-RDNA2, Intel iGPU, any Vulkan GPU |
| `:docker7-cpu` | Multi-threaded CPU (multi-arch) | Any platform (amd64/arm64) |
| `:docker7-converter` | CPU + Torch/Spandrel | Supported community-model conversion to ONNX |

Choose a rolling tag or pin an image version.
- `:docker7` — rolling tag family (Watchtower auto-updates)
- `:docker7-v1.8.3.43` — example NVIDIA version pin
- `:v1.8.3.43-<backend>` — published backend pin (e.g. `:v1.8.3.43-intel`)
- To go back, use the previous images: `:v1.8.3.35` for NVIDIA, `:v1.8.3.35-<backend>` for the others
- `:rc-v<version>[-backend]` — release-candidate images, published ahead of a release when one is wanted; `:rc-v<version>-<commit>[-backend]` pins the exact build. Check which commit a candidate was built from (the container log's `Commit:` line, or `APP_COMMIT` in `docker inspect`). The first `:rc-v1.8.3.36…` build, from commit `0c22b85`, predates the AMD fix for issue #98: its AMD image still has the ROCm 6.2 base and runs on the CPU (issue #102). v1.8.3.33 to v1.8.3.35 went straight to release.

CUDA is the default: keep `SKIP_TENSORRT=true`. Enable TensorRT only with compatible libraries in the image. See [Docker setup and controlled updates](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/main/docker-ai-service/README.md).

---

## Architecture

**Stable source on main** · v1.8.3.43

Jellyfin's plugin system tries to load ALL `.dll` files as .NET assemblies. Native C++ libraries (ONNX Runtime, CUDA, OpenCV) caused `BadImageFormatException` crashes in older versions. The solution: a Docker microservice architecture where the plugin (only ~1.6 MB) communicates with an external AI container via HTTP.

```
┌──────────────────────────────────────────┐
│  Jellyfin Server                         │
│  ┌────────────────────────────────────┐  │
│  │  AI Upscaler Plugin v1.8.3.43   │  │
│  │  ~1.6 MB — No native DLLs         │  │
│  │  Sends frames via HTTP             │  │
│  └──────────────┬─────────────────────┘  │
└─────────────────┼────────────────────────┘
                  │ HTTP POST /upscale
                  ▼
┌──────────────────────────────────────────┐
│  AI Upscaler Docker Container            │
│  ┌────────────────────────────────────┐  │
│  │  Python + FastAPI + OpenCV DNN     │  │
│  │  CUDA / ROCm / OpenVINO / CPU     │  │
│  │  Real-ESRGAN, SPAN, SwinIR, DAT2 │  │
│  │  EDVR-M, RealBasicVSR, AnimeSR  │  │
│  │  EDSR, FSRCNN, ESPCN (76+ models) │  │
│  │  Web UI for Model Management      │  │
│  └────────────────────────────────────┘  │
└──────────────────────────────────────────┘
```

---

## How It Works

Choose a playback mode for the web client or process files ahead of time for other devices.

### Pre-Upscaling (Batch Processing)
The **Scheduled Task** ("Scan & Upscale Library") runs daily at 3 AM and:
1. Scans your library for videos below the configured resolution (default: 1080p)
2. Skips already upscaled files (files with `_upscaled` suffix)
3. **Auto-selects the best model** per video from genre (anime vs live-action), resolution, available multi-frame models **and what your hardware can actually run** — an over-budget pick is swapped for an affordable one with the reason written to the log, so a CPU-only NAS is never handed a full restoration net
4. For each low-res video: extracts frames via FFmpeg → upscales through AI → reassembles into a new video
5. With multi-frame VSR models (EDVR-M, RealBasicVSR, AnimeSR): uses 5-frame sliding window for temporal consistency
6. Saves the upscaled version alongside the original (e.g., `Movie_upscaled.mkv`)

This is ideal for users **without powerful servers** — upscaling happens overnight.

### Image Upscaling
The **Scheduled Task** ("Scan & Upscale Library Images") runs weekly on Sunday at 4 AM and:
1. Scans all library items for low-resolution posters, backdrops, thumbnails, logos, and banners
2. Uses different thresholds: posters < 600x900, backdrops < 1280x720
3. Auto-scales: 4x for very low-res images, 2x otherwise
4. Also available on-demand via `POST /api/upscaler/upscale-images/{itemId}`

### Auto Mode — what it decides, and what it will not

Auto mode is on by default. For every video it answers three questions and tells you the answer:

| It decides | From | What it will **not** do |
|---|---|---|
| **Which model** | Content type (genre), source resolution, whether multi-frame models are loaded, and the hardware class the AI service reports | Override a model you selected yourself under *Preferred Anime / Live-Action Model* — that is annotated, never replaced |
| **Which scale** | The source size. SD gets a full 4x restore; 720p and 1080p get 2x; a source that is already 4K is **cleaned up, not enlarged** | Overshoot that target silently — going past it is always a reported substitution with a reason you can read |
| **Which filter** | Content type | Apply one. **Ever.** As of v1.8.3.20 auto never writes a filter preset - it offers one in the player's Auto tab and the sidebar with an Apply button, and only when its opinion differs from yours. Filters are taste; models are technique |

The reason is visible wherever the decision is: the dashboard, the in-player **Auto** tab, and the library-scan log (at Information level, because batch runs happen when nobody is watching).

If the AI service is unreachable, auto does not block — it runs uncapped with the hardware class marked *unknown*.

**In the player**, the panel's first tab is *Auto*: the decision for the file that is playing, plus live switches for auto mode, video filters, face restoration and real-time upscaling. Everything there takes effect immediately, without opening the full configuration page.

### Real-Time Upscaling During Playback
Choose a mode in the player or let **Auto** select one for the current video.

- **WebGL (sharpen)** — a Lanczos2 + CAS sharpening shader on your browser's GPU. Zero latency, works on any WebGL device. *Not AI* — the always-available baseline.
- **Anime4K (anime shader)** — the Anime4K 4.0.1 GLSL filter (a *shader*, not a neural net), embedded in the plugin and run client-side via WebGL. Best for anime; auto-falls back to WebGL if the client lacks WebGL2 float textures.
- **WebGPU AI (client GPU)** — a real Real-ESRGAN compact model via onnxruntime-web on **WebGPU**, running on *your* GPU in the browser. Real neural-net AI, no server needed.
- **Server AI** — frames are sent to the Docker AI service, upscaled with the selected model (Real-ESRGAN / SwinIR / DAT2 / …), and rendered back. Highest live quality; needs a capable server GPU.
- **Batch (scheduled task)** — for guaranteed best quality, upscale the whole file once on the server and just play the `_upscaled` result — and reach the TVs/phones nothing else can.

**Pair it with what you already have:** on a desktop browser you can also use your GPU's own VSR (NVIDIA RTX Video Super Resolution / Intel VSR); for mpv there's mpv-shim + Anime4K. This plugin is the *hub* that brings anime/AI upscaling to every web/TV/mobile client **and** batch-upscales your whole library.

**How it decides:** At playback start, a benchmark runs against the Docker service. If the server can process frames fast enough (≥80% of video FPS), it uses Server AI mode. Otherwise, it falls back to WebGL. If the server cannot keep up during playback (under half the video's frame rate for 5 s) it switches to Lanczos (WebGL); while the service asks it to wait, it hides the stale frame and resumes when the server recovers.

**Visual indicators:**
- FPS overlay (top-left corner): Shows current FPS, mode, and model
- Button dot: Green = Server AI, Blue = WebGL
- Menu section: Toggle on/off, switch modes manually

### Object Masking
Covers things you do not want on screen. It exists because of [discussion #11](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/discussions/11): a user's dog loses her mind whenever a dog or cat appears on TV.

**Setup (three steps):**

1. **Models** tab → download **YOLOv3-tiny (object detection)**. Since v1.8.3.26 it is in the catalog with a verified sha256, so the plugin fetches and checks it for you (earlier builds needed a manual import, and before v1.8.3.25 the import was rejected outright).
2. On the **Settings** tab, tick *Enable Object Masking*, enter the model id, pick the classes (`animals` by default), save, then press **Load Detection Model**.
3. Start a video. The player's capture loop sends each frame to the masking endpoint instead of the upscaler, and draws the covered frame back onto the overlay. The switch is also in the player menu under *Auto → Cover objects*.

**It replaces real-time upscaling while it runs.** Two full inference passes per frame — upscale *and* detect — do not keep up with playback on any realistic server, so the stream does one or the other. Batch upscaling is unaffected.

You can also drive it directly, without the player:

```bash
# load a detector you imported earlier (none ships - see below)
curl -X POST "$BASE/models/load-detector" -H "X-Api-Token: $TOKEN" \
     -F model_name=tiny-yolov3 -F input_size=416

# cover every animal in a frame with a solid box
curl -X POST "$BASE/detect-mask?classes=animals&mode=box&pad=12" \
     -H "X-Api-Token: $TOKEN" --data-binary @frame.jpg -o masked.jpg
```

`classes` takes COCO names or the `animals` group, `mode` is `box` or `blur`, and `pad` grows each box — a detector's box hugs the animal, and the ears sticking out set a dog off just as well. The reply carries `X-Detections`.

**Why not ffmpeg's `dnn_detect`, which is what was asked for:** jellyfin-ffmpeg is built without any DNN backend — 46 `--enable-*` flags and not one of `libopenvino` / `libtensorflow` / `libtorch`, with the string `dnn` absent from the build entirely. Those filters cannot run on the ffmpeg Jellyfin ships, whatever the plugin passes them. Accepting arbitrary `-vf` would also be a security hole rather than a feature: ffmpeg filter syntax includes `movie=` and `subtitles=`, both of which read files, so it would hand every authenticated user a file-read primitive.

**The detector is downloaded, not bundled.** Since v1.8.3.26 `tiny-yolov3` is a catalog entry with a verified sha256, so the Models tab fetches and checks it exactly like an upscaler. That pin was computed from the bytes of the file itself, after checking its sha384 against the OpenVINO model zoo's own `model.yml` — until that was done, the honest answer was "bring your own", because inventing a pin would break the guarantee the importer exists to provide. You can still import any other detector through the upload path, which pins and verifies it the same way. Both families work: single-head exports (YOLOv5/v7/v8/v9) and the NMS-head ONNX YOLOv3 exports. The service tells them apart by reading the loaded model's own inputs and outputs, and rejects one it does not recognise at load time — a misread tensor does not raise, it paints boxes over the wrong part of the picture.

### Player Integration
The in-player button lets you:
- Select from **78 catalogued models** (+ hundreds importable from OpenModelDB) across 12 categories (Real-ESRGAN, SPAN, SwinIR, DAT2, EDVR-M, RealBasicVSR, AnimeSR, APISR, EDSR, LapSRN, FSRCNN, ESPCN, ncnn-Vulkan)
- Choose scale factor (2x, 3x, 4x, 8x)
- Toggle real-time upscaling and switch modes
- Quick access via keyboard shortcuts (Alt+U, Alt+M)

---

## Changelog

[All releases and ZIP files](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases) · [Detailed changelog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/changelog.html) · [Weekly model checks](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/model-agent.yml)

<details>
<summary>Stable release highlights from v1.8.3.33 to v1.8.3.43</summary>

**Fixed in v1.8.3.43:**
- Upscaled videos had shifted colours in HD (converted with BT.601, untagged). They are tagged BT.709 now. Audio sync, aspect ratio, rotation, all audio tracks and subtitles are kept.
- A failed or cancelled job no longer deletes an earlier upscaled file, and with **Persist queue across restarts** turned on (off by default) the queue now really continues after a server restart.
- Security: fourteen routes that start, list or cancel jobs or return frames from library items now require an administrator.
- Saving while the AI service is offline keeps the selected model. Settings export and import are complete.
- AI service (Docker images 1.8.3.43): the Intel image runs on HD and UHD Graphics up to the 10th generation again, the Vulkan image downloads its models and processes them in small tiles, and the recommendation names a model that uses your GPU. The AMD image uses ROCm 7.2 (issues #98, #102).

**Fixed in v1.8.3.37:**
- Real-time upscaling never started for users who are not administrators: the player read its settings through Jellyfin's admin-only plugin configuration (HTTP 403). It now reads `GET /Upscaler/config`, which carries only the player's settings and never the AI service URL, its token or the webhooks. Changing settings from the player menu still needs an administrator.
- Security: a library file name containing quotes could run script in the admin's dashboard (the queue table put it into an attribute unescaped). Quotes are escaped now.
- Security: the library list (with server folder paths) and the job queue were open to every signed-in user, who could also queue GPU-heavy jobs and cancel other people's. They are admin-only now.
- Security: the WebGPU AI mode sent the viewer's Jellyfin token to HuggingFace with every model download and followed whatever the model owners uploaded next. It now sends no credentials, pins every model to a commit and checks its SHA-256. The mode loads models again (its original repository had disappeared).
- New: a Pre-upscaled tab (from PR #101 by tumo07) lists library videos below the configured resolution and whether an upscaled copy exists. The WebGL engine keeps the aspect ratio, redraws on a paused seek and sizes its canvas to the screen.
- AI service (Docker images): the AMD image uses ROCm (issue #98), the NVIDIA and Intel builds check that their GPU provider really loads, Pillow (39 advisories) is gone from every service image, and the Vulkan image's ncnn path upscales correctly. ImageSharp 4.1.3 replaces 3.x, which had five advisories.

**Fixed in v1.8.3.35** (reported in GitHub issue #75):
- The player button never appeared when Jellyfin could not write its web client's `index.html`: on a default Windows install (the server runs as NetworkService under `Program Files`), with the Debian package, snaps and read-only containers. It showed only in a tab that had opened the plugin's settings. The plugin now adds its script to the page as Jellyfin serves it; the file on disk is left alone.
- Behind a Jellyfin base URL (for example `/jellyfin`), the Lanczos, Anime4K and WebGPU real-time engines never loaded: they were requested without the base URL, and Jellyfin redirected the request to its start page. They now load relative to the web client.

**Fixed in v1.8.3.34** (reported in GitHub issues #86 and #87 on 2026-09-24):
- Real-time upscaling never started in the web client. Every video showed "Video color metadata unavailable; realtime processing cannot be validated" and the menu stayed on Standby. Since v1.8.3.31 the player looked for the playing item in the page address, where Jellyfin 10.9 and later no longer put it. It now reads the item from the video's stream address, or from the web client's playback request when Jellyfin transcodes, and checks the colour format of the version that actually plays.

**Fixed in v1.8.3.33** (found in a review of v1.8.3.31–v1.8.3.32 on 2026-09-24):
- Real-time upscaling refused some SDR videos with an "HDR" message, in every mode: DVD/SD rips tagged `smpte170m`/`bt470bg` and untagged 10-bit files. HDR now needs real evidence (a PQ/HLG transfer, an HDR range, dynamic metadata, or BT.2020 without an SDR transfer).
- Library jobs refused untagged 10-bit files (common for anime encodes) with `HDR requires PQ/ST.2084`.
- HDR batch output kept the model's colour but not its detail. It keeps the detail now, and the model gets a fuller-range frame to work on.
- Server AI mode showed a slideshow on a slow server and froze the last frame during outages. A stale frame is hidden after 1.5 s now, and a server delivering under half the video's frame rate for 5 s hands over to Lanczos.

**New in v1.8.3.33:** a redesigned in-player menu (live frame-rate readout, filter previews on the playing frame, phone and TV layouts) and settings page (keyboard- and remote-friendly tabs).

</details>

## Download statistics

The GitHub badge counts ZIP downloads across all public releases, including previews, updates and repeat downloads. GitHub does not report unique users or active installations. Docker pulls are counted separately.

The [weekly refresh](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/import-catalog-refresh.yml) reads every page of the GitHub Releases API and excludes drafts, checksums and release notes.

## Troubleshooting

### Plugin shows "Not Supported"
1. Uninstall old versions (v1.4.x)
2. Delete old plugin folder from Jellyfin plugins directory
3. Restart Jellyfin
4. Install the latest version fresh from repository

### Player button not showing
1. The button only appears in **web browsers** (Chrome, Edge, Firefox, Brave), not in the native apps (Windows app, mobile, TV). Open Jellyfin via `http://YOUR_IP:8096`.
2. Since v1.8.3.35 the plugin adds its script to the web client's page as Jellyfin serves it, so a read-only web folder no longer matters (Windows installer, Debian package, snap, read-only containers). After a restart and the first page load, the log (Dashboard → Logs) shows `Player script injected via …` or `Player script added to index.html as Jellyfin serves it`.
3. Neither line? Then Jellyfin is not serving the web client itself (for example, a separate web server serves jellyfin-web), and the plugin cannot reach the page.
4. On v1.8.3.34 or older, including v1.8.3.31 for Jellyfin 10.11, the plugin can only edit the file itself. If the log says `Could not inject player script into index.html`, give Jellyfin write access to the `index.html` it names, then restart Jellyfin:
   - **Windows installer:** Jellyfin runs as the NetworkService account by default, which cannot write to `Program Files`. In an administrator Command Prompt, run `icacls "C:\Program Files\Jellyfin\Server\jellyfin-web\index.html" /grant *S-1-5-20:M` and restart the "Jellyfin Server" service. If you run the tray app instead of the service, use `/grant "%USERNAME%":M`.
   - **Debian/Ubuntu package:** `sudo chown jellyfin /usr/share/jellyfin/web/index.html`, then `sudo systemctl restart jellyfin`.

   Until then, opening the plugin's settings page loads the button into that browser tab only; reloading the tab removes it again. A Jellyfin update replaces `index.html`, so repeat the step if the warning returns.

There is no "Upscale" button on item pages: whole libraries are upscaled by the scheduled task "Scan & Upscale Library" (Dashboard → Scheduled Tasks).

### Docker container not starting
```bash
# Check logs
docker logs jellyfin-ai-upscaler --tail 50

# Health check
curl http://YOUR_SERVER_IP:5000/health

# GPU diagnostics
curl http://YOUR_SERVER_IP:5000/gpu-verify

# Check GPU (NVIDIA)
docker run --rm --gpus all nvidia/cuda:12.2.2-base-ubuntu22.04 nvidia-smi
```

### GPU not detected
- **NVIDIA RTX 5000 (Blackwell)**: Requires CUDA 12.8+ — use latest `:docker7` image. Compute capability sm_120 auto-detected.
- **NVIDIA RTX 4000/3000/2000**: Install `nvidia-container-toolkit`, use `--gpus all`. TensorRT is skipped by default — set `SKIP_TENSORRT=false` only when the image includes compatible TensorRT libraries. CUDA remains the default.
- **Intel**: Use `:docker7-intel` with `--device=/dev/dri`. Since image 1.8.3.44 the container finds the group of the GPU itself. HD and UHD Graphics up to the 10th generation need image 1.8.3.43 or newer
- **AMD**: Use `:docker7-amd` with `--device=/dev/kfd --device=/dev/dri`. Cards before RDNA2: use `:docker7-vulkan` with `ncnn-animevideo-x2`
- **All**: `http://YOUR_SERVER_IP:5000/doctor` checks the setup and names the fix
- **Apple Silicon** runs the Docker image on CPU. For Core ML, follow the [native Alpha 5 guide](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.42-alpha.5/docker-ai-service/NATIVE.md).
- **Windows** users can start with Docker CPU or test NVIDIA CUDA on supported WSL2 setups. For compatible AMD, Intel and NVIDIA DirectX 12 devices, try the Alpha 5 native DirectML installer. The Linux ROCm and render-node instructions require a suitable Linux host.

### Proxmox LXC GPU Passthrough

Pass the GPU to the LXC as a device, in the web interface under **Resources → Add → Device Passthrough** or in `/etc/pve/lxc/<id>.conf`. The number is the group `render` inside the LXC (`getent group render`):

```bash
dev0: /dev/dri/renderD128,gid=104
```

Remove older `lxc.mount.entry` lines for `/dev/dri`, because an unprivileged LXC loses the group of the GPU that way. In the LXC, start the container with `--device=/dev/dri` as above.

### Upscaling not working
1. Verify Docker container is running: `docker ps --filter name=jellyfin-ai-upscaler`
2. Test connection: `curl http://YOUR_SERVER_IP:5000/health`
3. Check GPU diagnostics: `curl http://YOUR_SERVER_IP:5000/gpu-verify`
4. Check AI Service URL in plugin settings
5. Check Docker logs for errors

### Checksum mismatch on install
If Jellyfin reports a checksum mismatch, stop the installation and check the package source.
1. Wait 5 minutes for GitHub CDN to refresh
2. Remove and re-add the repository URL
3. Retry the install. If the mismatch persists, report the version and repository URL in [Issues](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues).

---

## Support

Start on the **[project website](https://kuschel-code.github.io/JellyfinUpscalerPlugin/)**. Type a question into **Ask AI** or open a guide below. Remove tokens, server addresses and private paths before sharing logs.

| I need help with… | Guide |
| --- | --- |
| Installing the plugin or starting Docker | [Installation](https://kuschel-code.github.io/JellyfinUpscalerPlugin/installation.html) |
| Choosing a GPU backend or diagnosing CPU fallback | [Hardware guide](https://kuschel-code.github.io/JellyfinUpscalerPlugin/hardware.html) |
| Picking a model for a film or series | [Model catalog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/models.html) |
| Changing settings for playback or library jobs | [Configuration](https://kuschel-code.github.io/JellyfinUpscalerPlugin/configuration.html) |
| Fixing a missing player button or an installation error | [Troubleshooting](https://kuschel-code.github.io/JellyfinUpscalerPlugin/troubleshooting.html) |

**Still stuck?**

- [Check common issues in this README](#troubleshooting).
- [Report an issue](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues) with your Jellyfin version, plugin version, Docker tag and steps to reproduce it.
- [Jellyfin 12 compatibility notes](docs/JELLYFIN-12-READINESS.md) describe the checks for server compatibility, playback and HDR.

## AI-assisted development

[Kuschel-code](https://github.com/Kuschel-code) uses **Claude** by Anthropic and **ChatGPT and Codex** by OpenAI to write code, investigate bugs, create tests and prepare documentation.

## License

The plugin is available under the [MIT License](LICENSE). Imported models retain their own licenses.

The [Jellyfin icon](https://github.com/jellyfin/jellyfin-ux/blob/69a2b7b1237732a134dd501ff55b9404cf2d1601/logos/SVG/jellyfin-icon--color-on-light.svg) is an unmodified asset from the Jellyfin project, used under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) to identify the compatible server. This plugin is independent of the Jellyfin project.
