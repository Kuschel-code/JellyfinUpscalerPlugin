"""Real-pixel cover for the ncnn backend (the docker7-vulkan image).

Nothing ever ran this path, and it shipped with three defects no test could see:

- It fed the network 0..255 BGR. The realsr-/realesrgan-ncnn-vulkan models expect RGB
  scaled to 0..1 and return 0..1 RGB: their reference code divides by 255 before the
  network and multiplies by 255 after it. On a real photo the old feed came out
  smeared, with colour fringes, worse than bicubic.
- It handed ncnn plain slices of the frame as tiles. Mat.from_pixels reads its buffer
  as packed rows and ignores numpy strides, so every frame larger than one tile
  (ONNX_TILE_SIZE, 512) was upscaled from the wrong pixels.
- "Downloading" an ncnn model answered "bundled, no download needed" for files that
  no image has ever contained, and the load then failed with a generic error.

These tests run real ncnn on the CPU with a tiny hand-written network instead of a
200 MB GAN. Each of its layers exposes one of those mistakes:

  Convolution 1x1  keeps R and G and zeroes RGB channel 2, which is blue.
                   Fed BGR, it zeroes red instead.
  Clip 0..1        what a 0..1 model does to values outside its range. Fed 0..255,
                   every pixel saturates.
  Interp x4        a nearest-neighbour upscale, so the expected output is exact.
"""
import hashlib
import os
import struct
import sys
import tempfile
import time
import zipfile

import numpy as np
import pytest

# Declared in requirements-test.txt: these tests assert on real pixels, so stubbing
# either module would let them pass while proving nothing.
ncnn = pytest.importorskip("ncnn")
cv2 = pytest.importorskip("cv2")
from fastapi.testclient import TestClient  # noqa: E402

MODEL_ID = "ncnn-realesrgan-x4"
MANUAL_ID = "ncnn-realsr-x4"          # no verified source, so the user supplies the files

_PARAM = """7767517
4 4
Input            data      0 1 data
Convolution      dropblue  1 1 data rg 0=3 1=1 5=0 6=9
Clip             clip01    1 1 rg rgc 0=0.0 1=1.0
Interp           up4       1 1 rgc output 0=1 1=4.0 2=4.0
"""

# Convolution weights, [out][in] for a 1x1 kernel: out0 = in0 (R), out1 = in1 (G),
# out2 = 0. ncnn reads a 4-byte flag before the weights; 0 means raw float32 follows.
_WEIGHTS = [1, 0, 0,
            0, 1, 0,
            0, 0, 0]


def _install_model(models_dir, model_id=MODEL_ID):
    with open(os.path.join(models_dir, f"{model_id}.param"), "w", encoding="ascii") as f:
        f.write(_PARAM)
    with open(os.path.join(models_dir, f"{model_id}.bin"), "wb") as f:
        f.write(struct.pack("<I", 0) + struct.pack("<9f", *_WEIGHTS))


def _expected(img):
    """What the model must return for a BGR frame: x4 nearest, blue dropped."""
    out = cv2.resize(img, None, fx=4, fy=4, interpolation=cv2.INTER_NEAREST)
    out[..., 0] = 0
    return out


@pytest.fixture
def service():
    """The real app with real OpenCV and real ncnn, auth off, empty model folder."""
    with tempfile.TemporaryDirectory() as tmp:
        dirs = {k: os.path.join(tmp, k) for k in ("models", "cache", "static", "config")}
        for d in dirs.values():
            os.makedirs(d)
        env = {
            "MODELS_DIR": dirs["models"], "CACHE_DIR": dirs["cache"],
            "STATIC_DIR": dirs["static"], "CONFIG_DIR": dirs["config"],
            "API_TOKEN": "disable",
        }
        old = {k: os.environ.get(k) for k in env}
        os.environ.update(env)
        for mod in ("app.main", "app"):
            sys.modules.pop(mod, None)
        try:
            from app import main as app_main
            assert app_main.NCNN_AVAILABLE, "ncnn is installed, so the backend must be on"
            with TestClient(app_main.app) as client:
                yield app_main, client, dirs["models"]
        finally:
            for k, v in old.items():
                if v is None:
                    os.environ.pop(k, None)
                else:
                    os.environ[k] = v
            for mod in ("app.main", "app"):
                sys.modules.pop(mod, None)


def _load(client, model_id=MODEL_ID):
    r = client.post("/models/load", data={"model_name": model_id, "use_gpu": "false"})
    assert r.status_code == 200, r.text
    assert r.json()["model_type"] == "ncnn"
    assert r.json()["using_gpu"] is False


def test_the_model_sees_rgb_in_0_1_and_the_frame_comes_back_as_bgr_0_255(service):
    app_main, client, models_dir = service
    _install_model(models_dir)
    _load(client)

    img = np.empty((24, 40, 3), np.uint8)
    img[:] = (40, 120, 200)                      # B, G, R
    img[5:9, 7:30] = (230, 15, 90)               # a block, so position matters too

    out = app_main.upscale_with_ncnn(img)

    assert out.shape == (96, 160, 3) and out.dtype == np.uint8
    # Blue is gone (the model dropped RGB channel 2); red and green came back intact.
    # Fed BGR, red would be gone. Fed 0..255, Clip would have flattened everything.
    assert np.abs(out.astype(int) - _expected(img)).max() <= 1


def test_frames_larger_than_one_tile_are_upscaled_from_their_own_pixels(service):
    app_main, client, models_dir = service
    _install_model(models_dir)
    _load(client)

    tile = app_main.ONNX_TILE_SIZE
    rng = np.random.default_rng(7)
    img = rng.integers(0, 256, (tile + 64, tile + 48, 3), dtype=np.uint8)   # 2x2 tiles

    out = app_main.upscale_with_ncnn(img)

    assert out.shape == (img.shape[0] * 4, img.shape[1] * 4, 3)
    assert np.abs(out.astype(int) - _expected(img)).max() <= 1


def test_an_ncnn_model_without_its_files_says_which_files_belong_where(service):
    app_main, client, models_dir = service
    names = (f"{MANUAL_ID}.param", f"{MANUAL_ID}.bin")

    for path in ("/models/download", "/models/load"):
        r = client.post(path, data={"model_name": MANUAL_ID})
        assert r.status_code == 409, (path, r.text)
        detail = r.json()["detail"]
        assert all(n in detail for n in names) and models_dir in detail, detail

    # The plugin's download button uses the background job; it must fail the same way
    # instead of reporting the "bundled, no download needed" success it used to.
    job = _download_job(client)
    assert job["status"] == "failed", job
    assert all(n in job["error"] for n in names), job

    listed = {m["id"]: m for m in client.get("/models").json()["models"]}
    assert listed[MANUAL_ID]["downloaded"] is False

    _install_model(models_dir, MANUAL_ID)
    app_main._invalidate_models_cache()

    assert client.post("/models/download", data={"model_name": MANUAL_ID}).status_code == 200
    r = client.post("/models/download-async", data={"model_name": MANUAL_ID})
    assert r.json().get("already_present") is True, r.text
    listed = {m["id"]: m for m in client.get("/models").json()["models"]}
    assert listed[MANUAL_ID]["downloaded"] is True


def _download_job(client, model_id=MANUAL_ID, timeout=10.0):
    """Start /models/download-async and poll it to its end state."""
    r = client.post("/models/download-async", data={"model_name": model_id})
    assert r.status_code == 200, r.text
    job_id = r.json()["job_id"]
    assert job_id, r.json()
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        job = client.get(f"/models/download-status/{job_id}").json()
        if job["status"] in ("completed", "failed"):
            return job
        time.sleep(0.05)
    raise AssertionError(f"download job {job_id} did not finish: {job}")


@pytest.fixture
def package(service, monkeypatch):
    """The catalog entry pointed at a small package, served without the network."""
    app_main, client, models_dir = service
    members = {"models/m.param": _PARAM.encode("ascii"),
               "models/m.bin": struct.pack("<I", 0) + struct.pack("<9f", *_WEIGHTS)}
    monkeypatch.setitem(app_main.AVAILABLE_MODELS[MODEL_ID], "ncnn_files", {
        os.path.splitext(n)[1]: (n, hashlib.sha256(d).hexdigest()) for n, d in members.items()})

    async def serve(url, temp_path, progress_cb=None):
        assert app_main._is_allowed_download_url(url)
        with zipfile.ZipFile(temp_path, "w") as z:
            for name, data in members.items():
                z.writestr(name, data)
    monkeypatch.setattr(app_main, "_stream_to_file", serve)
    return members


def test_a_catalog_ncnn_model_is_downloaded_and_loads(service, package):
    app_main, client, models_dir = service
    job = _download_job(client, MODEL_ID)
    assert job["status"] == "completed", job
    assert sorted(os.listdir(models_dir)) == [f"{MODEL_ID}.bin", f"{MODEL_ID}.param"]
    _load(client)
    img = np.full((20, 20, 3), 90, np.uint8)
    assert np.abs(app_main.upscale_with_ncnn(img).astype(int) - _expected(img)).max() <= 1


def test_a_changed_package_is_refused_and_leaves_nothing_behind(service, package):
    app_main, client, models_dir = service
    package["models/m.bin"] += b"x"
    assert client.post("/models/load", data={"model_name": MODEL_ID}).status_code == 500
    assert os.listdir(models_dir) == []


def test_a_tile_the_gpu_cannot_hold_is_retried_smaller(service, monkeypatch):
    app_main, client, models_dir = service
    _install_model(models_dir)
    _load(client)
    real, tried = app_main._upscale_ncnn_tiled, []

    def small_gpu(img, net, scale, tile):
        tried.append(tile)
        if tile > 100:
            raise app_main.NcnnInferenceError("no memory")
        return real(img, net, scale, tile)
    monkeypatch.setattr(app_main, "_upscale_ncnn_tiled", small_gpu)
    img = np.random.default_rng(1).integers(0, 256, (130, 170, 3), dtype=np.uint8)
    assert np.abs(app_main.upscale_with_ncnn(img).astype(int) - _expected(img)).max() <= 1
    app_main.upscale_with_ncnn(img)
    assert tried == [200, 100, 100]


def test_ncnn_uses_selected_hardware_or_reports_cpu(service):
    app_main, client, models_dir = service
    _install_model(models_dir)
    r = client.post("/models/load", data={"model_name": MODEL_ID, "use_gpu": "true", "gpu_device_id": 0})
    assert r.status_code == 200, r.text
    hardware = bool(hasattr(ncnn, "get_gpu_count") and ncnn.get_gpu_count()
                    and ncnn.get_gpu_info(0).type() in (0, 1, 2))
    assert r.json()["using_gpu"] is hardware
    assert r.json()["providers"] == (["VulkanComputeProvider"] if hardware else ["CPUExecutionProvider"])
    img = np.full((24, 40, 3), (40, 120, 200), np.uint8)
    assert np.abs(app_main.upscale_with_ncnn(img).astype(int) - _expected(img)).max() <= 1
    r = client.post("/models/load", data={"model_name": MODEL_ID, "use_gpu": "true", "gpu_device_id": 99})
    assert r.status_code == 200
    assert not r.json()["using_gpu"]


def test_the_gpu_calculates_in_full_precision(service, monkeypatch):
    """An HD Graphics 530 turned parts of 200x180 tiles black (NaN) with half-precision
    arithmetic. The reference tool turns it off as well. It must be set before loading."""
    app_main, client, models_dir = service
    _install_model(models_dir)
    seen = []

    class Net:
        def __init__(self):
            self.opt = type("Opt", (), {"use_fp16_arithmetic": True, "use_vulkan_compute": False})()

        def set_vulkan_device(self, _):
            pass

        def load_param(self, _):
            seen.append((self.opt.use_vulkan_compute, self.opt.use_fp16_arithmetic))
            return 0

        def load_model(self, _):
            return 0

    monkeypatch.setattr(app_main.ncnn, "Net", Net)
    monkeypatch.setattr(app_main, "_vulkan_device_usable", lambda _: True)
    r = client.post("/models/load", data={"model_name": MODEL_ID, "use_gpu": "true"})
    assert r.status_code == 200, r.text
    assert seen == [(True, False)]


def test_invalid_values_are_an_error_and_not_a_black_area(service):
    app_main, _, _ = service

    class Extractor:
        def input(self, *_):
            pass

        def extract(self, _):
            out = np.full((3, 360, 400), 0.5, np.float32)
            out[:, 300:, 100:] = np.nan
            return 0, out

    class Net:
        def create_extractor(self):
            return Extractor()

    with pytest.raises(app_main.NcnnInferenceError, match="invalid values"):
        app_main._upscale_ncnn_tiled(np.zeros((180, 200, 3), np.uint8), Net(), 2, 200)
