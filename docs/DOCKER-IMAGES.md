# Docker images: sizes, contents, reproducibility

Which image to choose is explained in the [guide of the AI service](../docker-ai-service/README.md).
This page holds the details behind it.

Download sizes of version 1.8.3.43, measured on Docker Hub on 2026-12-26 (compressed, `amd64`):

| Tag | Download | Contents |
|---|---:|---|
| `docker7-cpu` | 0.30 GB | ONNX Runtime for the processor, also for `arm64` |
| `docker7-apple` | 0.30 GB | the same for a Mac. Docker cannot use the graphics chip there |
| `docker7-vulkan` | 0.48 GB | plus ncnn with Vulkan, also for `arm64` |
| `docker7-converter` | 0.59 GB | `docker7-cpu` plus torch (processor) and spandrel |
| `docker7-intel` | 0.81 GB | OpenVINO and two Intel drivers, see below |
| `docker7` | 3.41 GB | CUDA and cuDNN 9, also published as `latest` |
| `docker7-amd` | 7.63 GB | ROCm 7.2 |

## Reproducibility: what each variant actually guarantees

Since v1.8.3.20 the images install a resolved `.lock` instead of the `.txt` with
ranges, and five of seven verify every wheel's hash.

| Variant | Installs | `--require-hashes` |
|---|---|:--:|
| `docker7` (NVIDIA) | `requirements-nvidia.lock` | yes |
| `docker7-cpu` | `requirements-cpu.lock` | yes |
| `docker7-intel` | `requirements-intel.lock` | yes |
| `docker7-vulkan` | `requirements-vulkan.lock` | yes |
| `docker7-apple` | `requirements-apple.lock` | yes |
| `docker7-converter` | `requirements-converter.lock` | **no** |
| `docker7-amd` | `requirements-amd.txt` | **no** |

The two exceptions are deliberate and neither is a shortcut:

- **converter** pulls CPU-only torch from `--extra-index-url download.pytorch.org`,
  which pip-tools cannot generate hashes against. Removing that index would pull
  PyPI's torch, i.e. the CUDA build, taking the image from 0.6 GB to roughly 2.5 GB - a very large price for a hash.
- **amd** resolves its stack inside the ROCm base. It still keeps `numpy<2` and
  `opencv<4.12` (see below); locking it here would fight that resolution rather than
  record it.

The converter still installs exactly the versions of its lock; what it does without is the
content guarantee - a re-uploaded wheel at the same version would install.

## The `docker7-amd` base

The base is `rocm/dev-ubuntu-22.04:7.2.4-complete`, and `onnxruntime-rocm` is pinned to `1.22.2.post3`,
which is built against exactly this ROCm. **Bump the two together or not at all.** With another ROCm
the library cannot be opened, and ONNX Runtime silently calculates on the processor (issue #98), although
`get_available_providers()` still lists ROCm. The build fails if a library does not resolve (`ldd`).

Without a graphics card, creating a ROCm session aborts the process. The service therefore tries it in a
child process first and names the reason in `/status` and `/doctor`. Inference on a real AMD card is not
verified, the project has none.

GPU targets of the wheel: gfx908, gfx942, gfx1030, gfx1100, gfx1101, gfx1200, gfx1201. Other
RDNA2/RDNA3 cards need `HSA_OVERRIDE_GFX_VERSION=10.3.0` / `11.0.0`.

`numpy<2` and `opencv-contrib-python<4.12` are left over from an older base and could be lifted in a
change of their own.

## The two Intel GPU drivers

The OpenVINO base ships Intel's OpenCL driver 24.48. That release dropped the graphics of
Gen8, Gen9 and Gen11: Broadwell to Comet Lake, Apollo, Gemini, Ice, Elkhart and Jasper Lake.
Up to v1.8.3.42 the image found no GPU on those machines and OpenVINO used the CPU.

`Dockerfile.intel` adds Intel's `intel-opencl-icd-legacy1` 24.35.30872.36 with its compiler
(IGC 1.0.17537.24), pinned by SHA-256. Both drivers are installed and each one takes its own
GPUs. The build fails if one of them is not registered or does not resolve its libraries.

Measured on an HD Graphics 530 (i5-6500) with one 640x360 frame:

| Model | GPU | CPU |
|---|---:|---:|
| `nomosuni-compact-x2` | 1.7 s | 4.9 s |
| `anime-compact-x4` | 9.0 s | 11.7 s |
| `ncnn-animevideo-x2` (Vulkan image) | 4.5 s | 3.2 s |
| `fsrcnn-x2` | always CPU | 0.45 s |

Such a GPU relieves the CPU, but it does not make real-time upscaling possible. Use the Intel
image for it, because the Vulkan image is slower there than the CPU.

The Vulkan image calculates in full precision (`use_fp16_arithmetic` off, as in
realesrgan-ncnn-vulkan). With half precision this GPU returned invalid values for some tile
shapes, which became black areas in the picture.

## Converter image: RAM guidance

`/models/convert-from-catalog` and `/models/convert-upload` hold the model in
memory while converting: the downloaded `.pth`, the torch model, and the
exported ONNX coexist briefly. Rules of thumb:

- Typical community models (1–100 MB): unproblematic, ~1 GB peak.
- Near the 500 MB upload cap (`MAX_MODEL_UPLOAD_BYTES`): expect **2–4 GB peak**.
- With less memory, lower `MAX_MODEL_UPLOAD_BYTES`.

Transformer architectures (DAT, SwinIR class) additionally need a CPU with
**AVX2** to convert — older CPUs fail with `Your CPU does not support FBGEMM`.
The UI shows that explanation verbatim. CNN models (Compact, ESRGAN, SPAN,
RealPLKSR — the large majority) convert on any CPU.

## Reproducible builds

Base images are pinned by `@sha256` digest in every Dockerfile. The Python
layer is resolved by the `lock-requirements` workflow **inside each variant's
real base image** (pre-installed packages change the outcome) and re-checked
weekly, so a floating transitive dependency cannot silently break the next
release — the failure mode that broke all six image builds in v1.8.3.4.

The pin alone would also freeze the system packages (OpenSSL, glibc and so on) at the day the
base was published. Every Dockerfile therefore runs `apt-get upgrade` before it installs its
own packages, and each release fetches the current Debian or Ubuntu updates. The CUDA, ROCm and
OpenVINO versions stay as pinned: the ROCm repositories in the AMD base are fixed to 7.2.4. In the
NVIDIA image the update skips NVIDIA's own repository, which would move `cuda-compat`.

`APP_VERSION` carries no default in any Dockerfile: CI injects it from the
release tag, and `verify-release.ps1` fails if a default reappears. A stale
default is what made the service report a wrong version through `/status`,
`/health` and the dashboard before v1.8.3.13.
