# Endpoint audit — which routes anything actually calls

Updated for v1.8.3.42-alpha.5 by extracting every `[HttpVerb(...)]` from
`Controllers/UpscalerController.cs` and searching for its real call form
(`Upscaler/<path>` and `api/Upscaler/<path>`) across three consumer groups:

| Group | Files |
|---|---|
| **ui** | `Configuration/*.html`, `Configuration/*.js` — the config page, player panel, sidebar, quick menu |
| **site** | `site/*.html` — the public documentation |
| **docs** | `*.md` |

**This is a report. Nothing here has been deleted.** A route with no caller is
not automatically dead: several are deliberate external API, and one is
groundwork for a feature that has not shipped. The point is to know which is
which. The Models tab loads the pinned ONNX choices from `GET Upscaler/models/featured` and uses `POST Upscaler/models/import` to install them.

## Summary

| | Count |
|---|---:|
| Routes on the controller | **73** |

Jellyfin 12 serves these routes under `/Upscaler/` relative to the configured base URL. The former `/api/Upscaler/` prefix in the sidebar and quick menu returned HTTP 404. Count controller actions separately from UI references. Dynamic paths and shared prefixes make substring counts unreliable.

## Administrator-only since v1.8.3.42

These 14 routes start work, read job paths, load models or return frames from any library item. They
accepted every signed-in user before: `POST /compare/{itemId}`, `POST /upscale-images/{itemId}`,
`POST /process`, `POST /process/item/{itemId}`, `GET /jobs`, `POST /jobs/{jobId}/pause`, `/resume` and
`/cancel`, `POST /preprocess`, the face-restore frame, load and unload routes, and both
`filter-preview` routes. `AdminOnlyEndpointTests` locks the list.

## Selected routes and their consumers

The Models tab uses the admin-only `POST Upscaler/preview/{itemId}` to generate a temporary SDR comparison.

### External API

Scripts and monitoring clients can use these endpoints with the required permissions.

| Route | Note |
|---|---|
| `POST /test` | Connection smoke test for external callers |
| `GET /info` | Plugin metadata |
| `GET /hardware`, `GET /hardware-info` | Two hardware reports with different shapes — see "Overlapping pairs" |
| `POST /upscale-images/{itemId}` | On-demand poster/backdrop upscale, documented in the README |
| `POST /process`, `POST /process/item/{itemId}` | Kick off a job without the UI |
| `POST /preprocess` | Batch entry point |
| `GET /health/detailed` | Monitoring probe |
| `GET /gpu-verify` | Diagnostic for support requests |

### Groundwork that has not shipped — keep, do not delete

| Route | Note |
|---|---|
| `POST /upscale-video-chunk` | Chunked/temporal upscaling plumbing from v1.8.2. No per-frame model needs it; a temporal-restoration sidecar would. Deleting it would mean rebuilding the same thing. |

### Queue and job management

The dashboard uses `POST /queue/add` to submit a video. It reads `GET /jobs` and constructs `/jobs/{jobId}/{action}` for job actions. The separate queue API includes `GET /queue`, `POST /queue/{jobId}/cancel`, `POST /queue/{jobId}/priority`, `POST /queue/pause` and `POST /queue/resume`. The add button alone does not expose those controls.

### Admin/maintenance without a surface

| Route | Note |
|---|---|
| `POST /service-config` | Push settings to the AI service |
| `GET /recommendations` | Deprecated alias kept for external callers; the UI moved to `/hardware-benchmark` |
| `GET /models/disk-usage` | How much disk the model cache uses |
| `POST /models/cleanup` | Evict cached models |

`disk-usage` + `cleanup` are the natural pair for a "Models" tab footer. The
Cache tab already has an eviction UI for a different cache, so the pattern
exists.

## Overlapping pairs worth naming

Three route families look interchangeable and are not. This is the reason a
blanket "alias them onto one schema" would break things:

| Route | Returns | Consumers |
|---|---|---|
| `GET /recommend` | Proxies the AI service: `tier`, `model`, `scale` the **hardware** can run | Plugin-internal (caches the tier) |
| `GET /hardware-benchmark` | **Local hardware benchmark**: `hardware.cpuCores`, `hardware.cudaAvailable`, `system.platform`, `recommendations` | 4 UI call sites |
| `GET /recommendations` | Deprecated alias of the row above, identical payload, warns once | external callers only |
| `GET /recommend-model` | **Content** pick for one video: model, scale, reason, signals, filter suggestion | Player, dashboard, sidebar |

`/recommendations` is misnamed — it is a hardware benchmark, not a
recommendation of the same kind as the other two. Aliasing it onto the
`/recommend` schema would delete `hardware.*` and `system.*` and break the
sidebar, the quick menu and the System tab. v1.8.3.20 therefore added
`GET /hardware-benchmark` with the identical payload, pointed the UI at it, and
left `/recommendations` in place as a deprecated alias that logs a warning once.

The same overlap exists for `GET /hardware` vs `GET /hardware-info` — both
unreferenced, both hardware reports, shapes not compared here. Worth a look
before either is documented as the external one.

## How to regenerate

The scan is a dozen lines of Python: extract `\[Http(Get|Post|...)\("([^"]*)"\)\]`
from the controller, then search each consumer group for `Upscaler/<stem>` and
`api/Upscaler/<stem>`, where `<stem>` is the route path truncated at its first
`{`. Re-run it when the route count changes.
