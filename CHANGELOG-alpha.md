# Jellyfin AI Upscaler v1.8.3.39-alpha.2

**Manual test build for Jellyfin 12 and .NET 10.** Jellyfin sees numeric version 1.8.3.39. The stable catalog remains on [v1.8.3.37](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/v1.8.3.37). This release contains only the plugin. Keep your existing AI service.

## Changes since Alpha 1

- MKV jobs retain additional audio tracks, subtitles and attachments. Video jobs now prefer the average frame rate when the reported rates disagree. Paths containing spaces are supported.
- HDR checks read decoded frame metadata when stream metadata is incomplete. Ambiguous HDR input is rejected. The Intel VA-API path uses the correct sharpening filter.
- The sidebar and quick menu use the correct Jellyfin routes and read the reported GPU mode. The plugin limits parallel access to OpenCV models.
- The alpha branch includes additional AI service fixes for concurrent OpenCV calls and GPU device access checks. These Python changes require a service built from that source. This release publishes no Docker image.

## Try the optional models

As an administrator, open **Models → Tested in Alpha 2 (ONNX)**, select an entry and choose **Import**. The AI service must accept uploads. The plugin downloads the selected file from its author and verifies SHA-256. Weights are separate from the ZIP. Your default stays unchanged.

- [StarSample V2 Lite FP32](https://github.com/Derpiesaurus/models/releases/tag/v2.0_Lite) adds a 2× option for cartoons.
- [StarSample V2 Lite NS FP32](https://github.com/Derpiesaurus/models/releases/tag/v2.0_Lite_NS) restores at 1× and keeps the original size.
- [LiveAction V1 SPAN](https://openmodeldb.info/models/2x-LiveActionV1-SPAN) pins the existing 2× film model by jcj83429. CC BY-NC-SA 4.0 restricts it to noncommercial use.

Derpiesaurus labels both StarSample releases CC0. OpenModelDB lists different terms. Verify the exact file's license before commercial use. All three imports completed short CPU video jobs. Compare the output on your own material.

## Install on a test server

1. Download the ZIP and SHA256SUMS.txt from this release. In the download directory run `sha256sum -c SHA256SUMS.txt` or compare the ZIP's SHA-256 using PowerShell Get-FileHash.
2. Stop Jellyfin. Back up the plugin and its settings. Move any existing AI Upscaler plugin folder outside the plugins directory.
3. Extract the ZIP directly into a new folder named `AI Upscaler Plugin_1.8.3.39` inside Jellyfin's plugins directory. The DLLs and meta.json belong at the top level of that folder.
4. Start Jellyfin and verify the alpha label on the plugin settings page. Reload the web client.

**Rollback:** Stop Jellyfin, remove the alpha folder, restore the previous plugin folder and settings, then restart. The stable feed will not automatically downgrade this higher numeric version.

## Limits and feedback

Tested on Jellyfin 12 with short SDR and PQ clips, two audio tracks and a text subtitle. Intel VA-API filtering was checked separately. GPU inference, HDR display quality, variable frame timing and long library jobs need further testing. MP4 may reject bitmap subtitles. Use MKV to retain them. This build does not resolve the AMD image report [#102](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/102) or guarantee GPU availability [#90](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues/90). Report the server version, image tag, GPU, steps and expected versus actual result in [Issues](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/issues). Remove credentials and private paths from logs.
