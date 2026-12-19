# Jellyfin AI Upscaler v1.8.3.38-alpha.1

**Manual test build for Jellyfin 12 and .NET 10.** Jellyfin sees numeric version 1.8.3.38. The stable catalog remains on [v1.8.3.37](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.37). This release contains only the plugin. Keep your existing AI service.

## What to test

- **System** shows the AI service's reported GPU state independently of the provider list. Check a GPU session and a CPU fallback against the service's `using_gpu` value. The UI supports both JSON naming conventions. An offline service has its own label.
- **Pre-upscaled** separates videos with missing dimensions from native HD. Check the new count and filter. Videos with a detected upscaled copy still appear as pre-upscaled.
- **Search and paging** ignore delayed responses to earlier searches. Refreshing after the library shrinks now returns the last available page.

## Install on a test server

1. Download the ZIP and SHA256SUMS.txt from this release. In the download directory run `sha256sum -c SHA256SUMS.txt` or compare the ZIP's SHA-256 using PowerShell Get-FileHash.
2. Stop Jellyfin. Back up the plugin and its settings. Move any existing AI Upscaler plugin folder outside the plugins directory.
3. Extract the ZIP directly into a new folder named `AI Upscaler Plugin_1.8.3.38` inside Jellyfin's plugins directory. The DLLs and meta.json belong at the top level of that folder.
4. Start Jellyfin and verify the alpha label on the plugin settings page. Reload the web client.

**Rollback:** Stop Jellyfin, remove the alpha folder, restore the previous plugin folder and settings, then restart. The stable feed will not automatically downgrade this higher numeric version.

## Limits and feedback

GPU execution, HDR and real playback on target hardware still need testing. No new Docker tags are published. This build does not resolve the AMD image report [#102](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/102) or guarantee GPU availability [#90](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/90). Report the server version, image tag, GPU, steps and expected versus actual result in [Issues](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues). Remove credentials and private paths from logs.
