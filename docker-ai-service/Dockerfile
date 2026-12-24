# === CPU Version ===
# FROM python:3.11-slim-bookworm

# === GPU Version (NVIDIA CUDA + cuDNN 9) ===
# CUDA 12.8 supports RTX 5000 series (Blackwell, sm_120) + RTX 4000/3000/2000
# Pinned by digest for reproducible, supply-chain-safe builds (digest fetched 2026-06-18; bump tag+digest together).
FROM nvidia/cuda:12.8.1-cudnn-runtime-ubuntu22.04@sha256:17e2934e1fa96152b14f78078bfbafd0f00f391df995dc6c641a720fce1202bb

# Set environment variables
ENV PYTHONDONTWRITEBYTECODE=1
ENV PYTHONUNBUFFERED=1
ENV DEBIAN_FRONTEND=noninteractive
ENV NVIDIA_VISIBLE_DEVICES=all
ENV NVIDIA_DRIVER_CAPABILITIES=compute,utility
# Skip TensorRT by default — CUDA alone is more reliable across GPU types
# Set SKIP_TENSORRT=false to re-enable TensorRT if your GPU supports it
ENV SKIP_TENSORRT=true

# Build-time metadata — REQUIRED build arg, set by CI from the release tag:
#   --build-arg APP_VERSION=<tag> --build-arg APP_COMMIT=$(git rev-parse --short HEAD)
# v1.8.3.13: no default here on purpose. Six Dockerfiles had drifted to 1.8.2
# while one said 1.8.3.8, so /status, /health and the dashboard reported a
# wrong, inconsistent service version. The code keeps a "dev" fallback for
# bare local runs; verify-release.ps1 asserts no Dockerfile re-introduces a
# version default.
ARG APP_VERSION
ARG APP_COMMIT=unknown
ENV APP_VERSION=${APP_VERSION} \
    APP_COMMIT=${APP_COMMIT}

LABEL org.opencontainers.image.title="Jellyfin AI Upscaler (NVIDIA CUDA)" \
      org.opencontainers.image.description="AI Upscaler Service with NVIDIA CUDA 12.8 + cuDNN 9 (RTX 50/40/30/20 + GTX 16/10)" \
      org.opencontainers.image.vendor="Kuschel-code" \
      org.opencontainers.image.source="https://github.com/Kuschel-code/JellyfinUpscalerPlugin" \
      org.opencontainers.image.documentation="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/blob/main/docker-ai-service/README.md" \
      org.opencontainers.image.licenses="MIT" \
      org.opencontainers.image.version="${APP_VERSION}" \
      org.opencontainers.image.revision="${APP_COMMIT}"

WORKDIR /app

# Install Python and system dependencies for OpenCV
# Note: TensorRT libraries are NOT installed — the CUDA base image does not include
# the TensorRT apt repo and SKIP_TENSORRT=true is the default. If TensorRT is needed,
# mount the TensorRT libs at runtime via -v or use the NVIDIA TensorRT container base.
# The pinned base keeps the packages of the day it was published, so the distribution's
# updates are installed here. APP_COMMIT above changes this layer's cache key, so every
# release fetches them again. sourceparts=- reads only sources.list, which is Ubuntu:
# NVIDIA's own repository in sources.list.d would move cuda-compat and the CUDA config
# packages past the 12.8 this image is pinned to.
RUN apt-get -o Dir::Etc::sourceparts=- update && \
    apt-get -y -o Dir::Etc::sourceparts=- -o Dpkg::Options::=--force-confold upgrade && \
    apt-get -o Dir::Etc::sourceparts=- install -y --no-install-recommends \
    python3 \
    python3-pip \
    libgl1 \
    libglib2.0-0 \
    libsm6 \
    libxext6 \
    libxrender1 \
    curl \
    && apt-get clean \
    && rm -rf /var/lib/apt/lists/* \
    && ln -s /usr/bin/python3 /usr/bin/python

# Copy requirements first for better caching
# v1.8.3.20 - installs the LOCK, not the .txt.
# The .txt carries human-readable ranges; the .lock is the resolved, hash-pinned
# build input (generated inside this exact base image by lock-requirements.yml).
# --require-hashes makes pip refuse anything whose content does not match, so a
# re-uploaded wheel at the same version can no longer slip in unnoticed.
COPY requirements-nvidia.lock ./requirements.lock

# Install Python dependencies (GPU version)
# Use python -m pip because the CUDA base image has pip3 not pip in PATH
# BuildKit cache mount persists pip's wheel cache across builds (shaves ~90% off rebuilds)
RUN --mount=type=cache,target=/root/.cache/pip \
    python -m pip install --require-hashes -r requirements.lock

# Build-time provider assert (issue #69 lesson): fail the build if the CUDA
# ExecutionProvider is not actually present. Prevents shipping a GPU image that
# silently runs on CPU (the exact failure mode of the Intel/AMD onnxruntime bugs).
RUN python -c "import onnxruntime as ort; p = ort.get_available_providers(); print('ONNX providers:', p); assert 'CUDAExecutionProvider' in p, 'BUILD FAIL: CUDAExecutionProvider missing - onnxruntime-gpu not correctly installed'"

# Issue #98 lesson: "available" only means compiled in. The CUDA EP library must also resolve
# the CUDA/cuDNN libraries of this base (cuBLAS 12, cuFFT 11, cuRAND 10, cuDNN 9), or a base
# or wheel bump silently runs on the CPU. ldd only reads the library; libcuda.so.1 comes from
# the host driver at runtime and is not a dependency of the EP library itself.
RUN set -e; \
    CUDA_EP="$(python -c "import os, onnxruntime; print(os.path.join(os.path.dirname(onnxruntime.__file__), 'capi', 'libonnxruntime_providers_cuda.so'))")"; \
    if [ ! -f "$CUDA_EP" ]; then echo "BUILD FAIL: $CUDA_EP missing"; exit 1; fi; \
    if ldd "$CUDA_EP" | grep "not found"; then echo "BUILD FAIL: the CUDA EP library does not resolve against this image's CUDA/cuDNN"; exit 1; fi; \
    echo "OK: CUDAExecutionProvider library resolves its CUDA/cuDNN libraries"

# Copy application code
COPY app/ ./app/
COPY static/ ./static/
COPY entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh

# Create non-root user for running the service
RUN groupadd -r appuser && useradd -r -g appuser -d /app -s /sbin/nologin appuser

# Data folders: models and managed API tokens
RUN mkdir -p /app/models /app/config && \
    chown -R appuser:appuser /app

# Expose API port
EXPOSE 5000

# No USER here: entrypoint.sh starts as root, looks up the GPU's group and the owner of the data
# folders and then runs the service as the unprivileged user appuser.

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=60s --retries=3 \
    CMD curl -f http://localhost:5000/health || exit 1

# Run the application via entrypoint
ENTRYPOINT ["/entrypoint.sh"]
CMD ["python", "-m", "uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "5000"]
