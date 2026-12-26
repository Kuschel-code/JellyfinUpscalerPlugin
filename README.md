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

Makes films and series sharper with AI. Either in advance: the server writes a larger copy next to the original, and every device can play it. Or while you watch in the browser. The original file is never changed.

> [!TIP]
> **Something not working?** [Paste your log on the website](https://kuschel-code.github.io/JellyfinUpscalerPlugin/). It names the cause, the log line that proves it and the steps to fix it, in English or German. You can also ask questions, by keyboard or microphone.

## Choose a release

<table>
  <tr><th align="left">Version</th><th align="left">Installation</th></tr>
  <tr>
    <td><strong>Latest version</strong><br><a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/latest">v1.8.3.44</a></td>
    <td><a href="#installation"><strong>Installation guide</strong></a> · <a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/latest">Release notes</a><br>For Jellyfin 12. Install it from the Jellyfin catalog to get updates.</td>
  </tr>
<!-- latest-plugin:start -->
<!-- latest-plugin:end -->
</table>

For Jellyfin 10.11 use [version 1.8.3.31](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.31).

## What it does

- **Films in the library.** A nightly scan or the queue makes a larger copy, `film_upscaled.mkv`, next to the original. Sound, subtitles and chapters are kept. HDR10 stays HDR10.
- **While you watch.** A button in the web player offers a fast sharpening filter, Anime4K for cartoons, a small AI model in the browser, or the AI on your server.
- **The right model by itself.** Automatic mode looks at the film and at your hardware and says why it chose a model. 56 models are in the catalog, hundreds more can be [added with one click](https://kuschel-code.github.io/JellyfinUpscalerPlugin/models-import.html).
- **Your rules.** Choose libraries, an own model for each library, hours of the night, picture filters, and compare ten seconds of a film before you start.
- **Posters and backdrops** can be enlarged as well.

What it needs: Jellyfin 12, and for everything except the browser modes the AI service, as a container or [as an ordinary program](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/main/docker-ai-service/NATIVE.md) on Windows and Mac. Without a graphics card one film takes many hours. See the [measured speeds](https://kuschel-code.github.io/JellyfinUpscalerPlugin/hardware.html#speed).

## Screenshots

From a test server that calculates on the processor, with synthetic test films. Click a picture to enlarge it.

<table>
  <tr>
    <td width="50%" valign="top"><strong>Dashboard</strong><br><a href="assets/screenshots/dashboard.png"><img src="assets/screenshots/dashboard.png" width="100%" alt="Dashboard with automatic mode, jobs and state of the AI service"></a><br><sub>State of the service, running jobs and automatic mode.</sub></td>
    <td width="50%" valign="top"><strong>Setup check</strong><br><a href="assets/screenshots/setup.png"><img src="assets/screenshots/setup.png" width="100%" alt="Setup check with graphics card, folders, token and model"></a><br><sub>Shows whether the graphics card really works, and the fix if not.</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><strong>Models</strong><br><a href="assets/screenshots/models.png"><img src="assets/screenshots/models.png" width="100%" alt="Model catalog with downloads and community models"></a><br><sub>Download, compare and add models.</sub></td>
    <td width="50%" valign="top"><strong>Comparison</strong><br><a href="assets/screenshots/comparison.png"><img src="assets/screenshots/comparison.png" width="100%" alt="The same frame before and after upscaling"></a><br><sub>Look at the result before you start a whole film.</sub></td>
  </tr>
</table>

## Installation

The [installation page](https://kuschel-code.github.io/JellyfinUpscalerPlugin/installation.html) has the same steps with more detail. TrueNAS, Unraid, Synology, Proxmox and Windows are under [Deployment](https://kuschel-code.github.io/JellyfinUpscalerPlugin/deployment.html).

### 1. Install the plugin

1. Open Jellyfin → Dashboard → Plugins → Repositories and press **+**.
2. Add this address:
   ```text
   https://raw.githubusercontent.com/Kuschel-code/JellyfinUpscalerPlugin/main/repository-jellyfin.json
   ```
3. Install **AI Upscaler Plugin** from the catalog and restart Jellyfin.

The browser modes work now. For everything else start the AI service.

### 2. Start the AI service

The plugin and the service share a secret. Create it once:

```bash
echo "API_TOKEN=$(openssl rand -hex 32)" > upscaler.env
```

Then start the image for your hardware. This one is for a machine without a graphics card:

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

For a graphics card change the tag and add its line, see [Docker image tags](#docker-image-tags). The [command generator](https://kuschel-code.github.io/JellyfinUpscalerPlugin/hardware.html#configurator) does it for you, and there is a [Compose file](docker-ai-service/docker-compose.yml). Keep port 5000 inside your home network.

### 3. Connect the two

1. Open Dashboard → Plugins → AI Upscaler Plugin → **Settings**.
2. Enter `http://<address of the service>:5000` and the value behind `API_TOKEN=`. If Jellyfin runs in a container, `localhost` does not work.
3. Save and press **Test Connection**.
4. Open **System → Setup check**. It shows whether the graphics card really calculates.

## Docker image tags

| Hardware | Tag | Extra line |
|---|---|---|
| Intel graphics from the 5th generation on, Iris Xe, Arc | `docker7-intel` | `--device=/dev/dri` |
| NVIDIA, with the [Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) on the host | `docker7` | `--gpus all` |
| AMD RX 6000 and newer | `docker7-amd` | `--device=/dev/kfd --device=/dev/dri` |
| Older AMD cards, others with a Vulkan driver | `docker7-vulkan` | `--device=/dev/dri` |
| No graphics card | `docker7-cpu` | |
| Mac (processor only) | `docker7-apple` | |
| Turns `.pth` models into ONNX | `docker7-converter` | |

These tags always point to the newest release. A fixed version looks like `v1.8.3.44` for NVIDIA and `v1.8.3.44-intel` for the others. All settings are in the [guide of the AI service](docker-ai-service/README.md), sizes in [image details](docs/DOCKER-IMAGES.md).

## AI models

Automatic mode chooses for you. If you want to choose yourself:

| For | Model | Factor | Hardware |
|---|---|---|---|
| A small home server | `fsrcnn-x2` | 2× | any processor |
| Everyday, light | `clearreality-x4`, `nomosuni-compact-x2` | 4×, 2× | strong processor, Intel graphics |
| Films | `realesrgan-x4`, `realesrgan-x2-plus` | 4×, 2× | graphics card |
| Most detail | `ultrasharp-v2-x4`, `nomos2-dat2-x4` | 4× | strong graphics card |
| Anime | `anime-compact-x4`, `apisr-anime-x2`, `realesrgan-animevideo-x4` | 4×, 2×, 4× | graphics card |
| Old, noisy recordings | `nafnet-denoise`, `dejpg-realplksr-1x` | 1× | graphics card |
| Vulkan image | `ncnn-animevideo-x2` | 2× | older AMD cards |

The [model catalog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/models.html) lists all of them with their licenses. Some models may not be used commercially.

## Settings

Everything works with the defaults. The [settings page](https://kuschel-code.github.io/JellyfinUpscalerPlugin/configuration.html) explains each one. Most used: the libraries and minimum size for the nightly scan, **Smart Night Mode**, the output codec, and **Mode** for playback.

## How it works

**Stable source on main** · v1.8.3.44

```text
┌──────────────────────────────────┐            ┌──────────────────────────────────┐
│  Jellyfin server                 │  one frame │  AI service, port 5000           │
│  AI Upscaler Plugin v1.8.3.44    │ ─────────▶ │  Python, ONNX Runtime, OpenCV    │
│  scan, queue, ffmpeg, player     │ ◀───────── │  NVIDIA, Intel, AMD or processor │
└──────────────────────────────────┘   larger   └──────────────────────────────────┘
```

ffmpeg reads the film, every frame goes through the AI, and a second ffmpeg writes the new file. Nothing is stored in between. The AI is a program of its own because the libraries for graphics cards take gigabytes, differ for each vendor and would crash Jellyfin with them. [More about it](https://kuschel-code.github.io/JellyfinUpscalerPlugin/architecture.html) · [REST API](https://kuschel-code.github.io/JellyfinUpscalerPlugin/api.html)

## Changelog

[All releases](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases) · [Detailed changelog](https://kuschel-code.github.io/JellyfinUpscalerPlugin/changelog.html)

## Download statistics

The GitHub badge counts ZIP downloads across all public releases, including previews, updates and repeat downloads. GitHub does not report unique users or active installations. Docker pulls are counted separately.

The [weekly refresh](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/import-catalog-refresh.yml) reads every page of the GitHub Releases API and excludes drafts, checksums and release notes.

## Troubleshooting

**Paste your log on the [project website](https://kuschel-code.github.io/JellyfinUpscalerPlugin/)** or look at [Troubleshooting](https://kuschel-code.github.io/JellyfinUpscalerPlugin/troubleshooting.html). The most common causes:

| Problem | Cause |
|---|---|
| Test Connection is red | `localhost` in the address although Jellyfin runs in a container, or two different tokens |
| The graphics card is not used | An image older than 1.8.3.44, the wrong tag, or a model that only runs on the processor (FSRCNN, ESPCN, LapSRN, EDSR) |
| No button in the player | It exists only in the browser and in apps that show the web page. Press `Ctrl+F5` after an update |
| “Not Supported” | Version 1.8.3.32 and newer need Jellyfin 12 |
| Checksum error | Remove the repository, restart Jellyfin, add it again |

`http://<address of the service>:5000/doctor` checks the setup and names the fix for each problem.

## Support

- Questions: **[Ask AI](https://kuschel-code.github.io/JellyfinUpscalerPlugin/)** on the project website, by keyboard or microphone.
- Bugs: [open an issue](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues) with the output of the setup check, your versions, your graphics card and the log lines around the error. Remove tokens, addresses and private file names first.
- [Contributing](https://kuschel-code.github.io/JellyfinUpscalerPlugin/contributing.html), also without programming: results from AMD, NVIDIA and Intel Arc cards help most.

## AI-assisted development

[Kuschel-code](https://github.com/Kuschel-code) uses **Claude** by Anthropic and **ChatGPT and Codex** by OpenAI to write code, investigate bugs, create tests and prepare documentation.

## License

The plugin is available under the [MIT License](LICENSE). Imported models retain their own licenses.

The [Jellyfin icon](https://github.com/jellyfin/jellyfin-ux/blob/69a2b7b1237732a134dd501ff55b9404cf2d1601/logos/SVG/jellyfin-icon--color-on-light.svg) is an unmodified asset from the Jellyfin project, used under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) to identify the compatible server. This plugin is independent of the Jellyfin project.
