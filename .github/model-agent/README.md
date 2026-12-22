# Weekly model agent

[Runs and manual controls](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/model-agent.yml) · [Workflow](../workflows/model-agent.yml)

GitHub Actions runs the agent on Mondays at 06:37 UTC. The existing website catalog refresh runs independently. Use **Run workflow** on main with one of these modes.

- **scan** checks sources and produces a report.
- **rehearse** also builds a disposable test package with a known control. The control cannot be selected for publication.
- **publish** runs the same policy as the weekly schedule. It releases at most one qualifying change, as a prerelease only.

To pause scheduled publication, choose **Disable workflow** in the Actions menu. Jobs share one concurrency group.

## Sources and gates

The model-report artifact lists recent ONNX assets from four GitHub projects, public Hugging Face ONNX search hits, held entries and the decision. Search hits alone cannot enter a build. An eligible file requires an OpenModelDB record, a trusted GitHub release or pinned Hugging Face revision, a matching independent SHA-256 and size, a matching file download, and a license from the allowlist. Hugging Face license metadata must match. GitHub licensing relies on the OpenModelDB record. This check does not resolve conflicting rights claims. Review policy.py to change trusted publishers or licenses.

The initial baseline covers ONNX digests in OpenModelDB commit 5a35f802749699031d5cbb6ea660b989ebd3ac3d. A new file digest for an existing model is eligible. Published digests are skipped. The historical StarSample control uses a pinned digest because its original release has no GitHub digest. It is never published.

Each FP32 ONNX file runs separately with the service import and inference functions in an offline, read-only container. The job rejects incompatible shapes, nonfinite results, unstable output and failed inference. Three small fixtures include a photo, odd-sized graphics and JPEG artifacts. Selection requires at least +0.2 dB average PSNR versus bicubic, no individual loss above 0.5 dB and a warm median of at most 500 ms at 128×96. These are screening thresholds. They do not measure motion quality, GPU speed or full-video throughput. Test the optional import on your material.

## Publication

The highest published numeric alpha is the base. When the stable release is newer than every alpha, the run still scans and reports, but publishing pauses until a reviewed alpha is out. The agent increments both Jellyfin's numeric build and the alpha suffix. It updates optional imports and documentation, tests the service, player and plugin, and packages only the runtime files. A separate job reproduces the Git tree and verifies the ZIP hash. It creates a new alpha branch and tag without overwriting existing refs. It verifies assets in a draft before publishing, verifies the public downloads, then updates only the marked release banner on main.

The workflow never publishes stable feeds, changes Docker tags or bundles third-party weights. If upload or verification fails after creating refs, inspect the draft and run logs before retrying. Existing branches and tags are never force-pushed.
