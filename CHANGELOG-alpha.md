# Jellyfin AI Upscaler v1.8.3.42-alpha.5

**Test release for Jellyfin 12 and .NET 10.** Use a separate test server. The stable catalog remains on v1.8.3.37.

This release fixes errors found in a review of the plugin, the player and the AI service.

## Fixed: video output

- Colours. Videos were converted with the BT.601 matrix and carried no colour tag, so players showed shifted colours in HD. Output is now tagged BT.709.
- Audio sync for variable-rate sources, the aspect ratio of anamorphic video such as PAL DVDs, rotated phone videos and sources with odd dimensions.
- Subtitles. MP4 output skips picture subtitles, which it cannot hold, instead of failing. MKV output converts MP4 text subtitles.
- A failed or cancelled job no longer deletes or damages an earlier result. Jobs write to a hidden partial file and replace the target only on success.
- The library scan no longer deletes existing upscaled files before processing them again. **Skip duplicates and copies** now has an effect.
- Filters: colour temperature, vignette and LUT files whose path contains a colon or an apostrophe.

## Fixed: queue and settings

- The queue was not saved on a normal installation because its folder did not exist. Queued and running jobs now continue after a server restart. A job is retried at most three times.
- Saving the settings while the AI service is offline no longer clears the selected model.
- Settings export and import cover every setting. The API token is left out and the webhook address is redacted.
- The player's main switch stops and starts real-time upscaling, and saving player filters keeps the stored values.

## Fixed: AI service

- A viewer who disconnects from a stream no longer blocks a processing slot.
- Damaged images no longer trigger the circuit breaker. Transparent logos stay transparent.
- Model cleanup keeps imported models, models in use and recent downloads.
- Half-precision models work in streaming and face restoration.

## Changed: check before you upgrade

- **Fourteen routes now require an administrator**, including `/process`, `/jobs`, `/preprocess`, `/upscale-images` and `/filter-preview`. Any signed-in user could call them before. [Full list](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/v1.8.3.42-alpha.5/docs/ENDPOINT-AUDIT.md)
- The **copy** output codec is gone. It stored PNG frames in the video file. Saved settings with this codec use libx264.
- Webhooks cannot reach private addresses through redirects or changing DNS answers.

The ZIP contains only the plugin. The AI service fixes need the matching test image, `kuscheltier/jellyfin-ai-upscaler:rc-v1.8.3.42` followed by `-amd`, `-vulkan`, `-intel`, `-cpu`, `-apple`, `-converter` or no suffix for NVIDIA. Use a separate container and back up your volumes. Rolling Docker tags are unchanged.

## Install on a test server

1. Download the ZIP and SHA256SUMS.txt from this release. In the download directory run `sha256sum -c SHA256SUMS.txt` or compare the ZIP's SHA-256 using PowerShell Get-FileHash.
2. Stop Jellyfin. Back up the plugin and its settings. Move any existing AI Upscaler plugin folder outside the plugins directory.
3. Extract the ZIP directly into a new folder named `AI Upscaler Plugin_1.8.3.42` inside Jellyfin's plugins directory. The DLLs and meta.json belong at the top level of that folder.
4. Start Jellyfin and verify the alpha label on the plugin settings page. Reload the web client.

**To roll back**, stop Jellyfin, remove the alpha folder, restore the previous plugin folder and settings, then restart. The stable feed will not automatically downgrade this higher numeric version.

## Validation limits

The video, queue, scan and access fixes were tested on Jellyfin 12.4 for Linux with the CPU service. GPU processing, HDR output and playback in TV apps were not tested. Verify the provider, actual GPU utilization and output on a short clip before scheduling a library. No model weights are bundled.
