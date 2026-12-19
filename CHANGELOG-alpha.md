# Jellyfin AI Upscaler v1.8.3.41-alpha.4

**Test release for Jellyfin 12 and .NET 10.** Use a separate test server. The stable catalog remains on v1.8.3.37.

## Added

- [Native AI service installers](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.41-alpha.4/docker-ai-service/NATIVE.md) for Windows, macOS and Linux. Start with a short clip and verify the loaded model in the dashboard.
- Windows DirectML selection for compatible ONNX models. Apple Silicon uses the native Core ML path. Linux users can choose AMD ROCm or Vulkan, NVIDIA CUDA, Intel OpenVINO or CPU.
- [Setup advisor](https://kuschel-code.github.io/JellyfinUpscalerPlugin/advisor.html), local support diagnostics and [known issues](https://kuschel-code.github.io/JellyfinUpscalerPlugin/status.html#known-issues).
- [Platform checks](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/compatibility.yml) on hosted Windows, macOS and Linux runners, including a separate AMD image build.

## Changed

The dashboard links to native setup and hardware recommendations. The service separates writable user data from the installed application. Check the [previous release](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.40-alpha.3) for preview and scheduling instructions.

The ZIP contains only the plugin. Upgrade the service separately for the backend changes. Test images use the prefix `kuscheltier/jellyfin-ai-upscaler:rc-v1.8.3.41` followed by `-amd`, `-vulkan`, `-intel`, `-cpu`, `-apple`, `-converter` or no suffix for NVIDIA. Use a separate container and back up your volumes. Rolling Docker tags are unchanged.

## Install on a test server

1. Download the ZIP and SHA256SUMS.txt from this release. In the download directory run `sha256sum -c SHA256SUMS.txt` or compare the ZIP's SHA-256 using PowerShell Get-FileHash.
2. Stop Jellyfin. Back up the plugin and its settings. Move any existing AI Upscaler plugin folder outside the plugins directory.
3. Extract the ZIP directly into a new folder named `AI Upscaler Plugin_1.8.3.41` inside Jellyfin's plugins directory. The DLLs and meta.json belong at the top level of that folder.
4. Start Jellyfin and verify the alpha label on the plugin settings page. Reload the web client.

**To roll back**, stop Jellyfin, remove the alpha folder, restore the previous plugin folder and settings, then restart. The stable feed will not automatically downgrade this higher numeric version.

## Validation limits

Hosted runners verify installation and behavior with the devices they expose. They cannot establish GPU performance on your machine. Verify the provider, actual GPU utilization and output on a short clip before scheduling a library. The Apple Docker image uses CPU. AMD ROCm requires a supported card and driver. No model weights are bundled.
