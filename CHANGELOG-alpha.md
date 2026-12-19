# Jellyfin AI Upscaler v1.8.3.40-alpha.3

**Prerelease for Jellyfin 12 and .NET 10.** Use a separate test server. The stable catalog stays on v1.8.3.37.

## What to try

- **Dashboard → Setup wizard & GPU repair** checks the configured service and explains AMD ROCm, Vulkan, Intel, NVIDIA, Apple, Windows and CPU setups. Review the model recommendation before saving. The optional local benchmark produces a JSON report for you to review. Sharing is manual.
- **Models → AI Comparison View** renders up to ten seconds of local SDR video at 5 fps without audio. Choose one or two installed single-frame models. The source appears on the left. Input is capped at 320 × 180. Frames are processed by your configured AI service, and the last model stays active. Enter your expected full-size processing speed and total bitrate for a rough time and file size estimate.
- **Settings → Library Scan** supports a model and quality profile for each library. Smart Night Mode waits between videos during playback or AI activity. Schedule the task inside the chosen window in server time. An active encode can finish after the window closes.
- [Model lab](https://kuschel-code.github.io/JellyfinUpscalerPlugin/lab.html) · [Hardware configurator](https://kuschel-code.github.io/JellyfinUpscalerPlugin/hardware.html#configurator) · [Build and model agent status](https://kuschel-code.github.io/JellyfinUpscalerPlugin/status.html) · [Previous alpha](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.39-alpha.2)

The ZIP contains the plugin. Weights and Docker images are separate. The [AI service source](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/tree/v1.8.3.40-alpha.3/docker-ai-service) updates provider reporting, clears stale GPU status when switching to OpenCV and checks the selected Vulkan device. Existing images do not receive these changes by installing the ZIP.

## Install on a test server

1. Download the ZIP and SHA256SUMS.txt from this release. In the download directory run `sha256sum -c SHA256SUMS.txt` or compare the ZIP's SHA-256 using PowerShell Get-FileHash.
2. Stop Jellyfin. Back up the plugin and its settings. Move any existing AI Upscaler plugin folder outside the plugins directory.
3. Extract the ZIP directly into a new folder named `AI Upscaler Plugin_1.8.3.40` inside Jellyfin's plugins directory. The DLLs and meta.json belong at the top level of that folder.
4. Start Jellyfin and verify the alpha label on the plugin settings page. Reload the web client.

**To roll back**, stop Jellyfin, remove the alpha folder, restore the previous plugin folder and settings, then restart. The stable feed will not automatically downgrade this higher numeric version.

## Validation limits

The preview was tested on Jellyfin 12 with a CPU model. A small ncnn test network also ran on Intel graphics through Vulkan. AMD ROCm, AMD Vulkan, NVIDIA, Apple and Windows hardware still need hands-on testing. The AMD image report [#102](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/102) remains outside this plugin release. For issues, include the image tag, device, model and reproduction steps. Remove credentials and private paths first.
