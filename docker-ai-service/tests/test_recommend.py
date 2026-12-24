"""Tests for the hardware-aware model recommendation (recommend_model + /recommend).

Uses the `client` fixture to load the app (heavy deps mocked); the branch tests
then drive recommend_model() directly with synthetic detected-hardware state.
"""
import pytest


def _set_hw(main, providers, gpu_list, vram, cores):
    main.state.providers = providers
    main.state.gpu_list = gpu_list
    main.state.gpu_memory = vram
    main.state.cpu_cores = cores
    main.state.gpu_name = (gpu_list[0]["name"] if gpu_list else "None")


def test_recommend_endpoint_returns_catalog_model(client):
    from app import main
    r = client.get("/recommend")
    assert r.status_code == 200
    d = r.json()
    assert d["recommended_model"] in main.AVAILABLE_MODELS
    assert d["recommended_scale"] in (2, 3, 4)
    assert d["tier"] and d["reason"] and "hardware" in d


def test_weak_cpu_gets_light_model(client):
    from app import main
    _set_hw(main, ["CPUExecutionProvider"], [], "Unknown", 2)
    rec = main.recommend_model()
    assert rec["recommended_model"] == "fsrcnn-x2"
    assert rec["recommended_scale"] == 2
    assert rec["tier"] == "weak-cpu"
    assert rec["hardware"]["gpu_active"] is False


def test_strong_cpu_tier(client):
    from app import main
    _set_hw(main, ["CPUExecutionProvider"], [], "Unknown", 16)
    rec = main.recommend_model()
    assert rec["tier"] == "strong-cpu"
    assert rec["recommended_model"] == "fsrcnn-x2"


def test_strong_gpu_gets_realesrgan(client):
    from app import main
    _set_hw(main, ["CUDAExecutionProvider", "CPUExecutionProvider"], [{"name": "RTX 4070"}], "12000 MB", 16)
    rec = main.recommend_model()
    assert rec["recommended_model"] == "realesrgan-x4"
    assert rec["tier"] == "strong-gpu"
    assert rec["hardware"]["gpu_active"] is True


def test_low_vram_gpu_gets_tiled(client):
    from app import main
    _set_hw(main, ["CUDAExecutionProvider"], [{"name": "GTX 1650"}], "4096 MB", 8)
    rec = main.recommend_model()
    assert rec["recommended_model"] == "realesrgan-x4-256"
    assert rec["tier"] == "mid-gpu"


def test_recommended_and_alts_always_in_catalog(client):
    from app import main
    _set_hw(main, ["OpenVINOExecutionProvider"], [{"name": "Arc A380"}], "garbage", 4)
    rec = main.recommend_model()
    assert rec["recommended_model"] in main.AVAILABLE_MODELS
    assert all(a in main.AVAILABLE_MODELS for a in rec["alternatives"])
    assert rec["recommended_model"] not in rec["alternatives"]


def _fresh_gpu_server(main, monkeypatch, vendor, provider, vram="Shared Memory"):
    """A GPU server that has not run a GPU model yet; an OpenCV model may be loaded."""
    _set_hw(main, ["CPUExecutionProvider"], [{"name": "GPU", "type": vendor}], vram, 4)
    monkeypatch.setattr(main.state, "use_gpu", True)
    monkeypatch.setattr(main.state, "gpu_failed", False)
    monkeypatch.setattr(main.state, "current_model_type", "opencv")
    monkeypatch.setattr(main, "NCNN_AVAILABLE", False)
    monkeypatch.setattr(main.ort, "get_available_providers", lambda: [provider, "CPUExecutionProvider"])


@pytest.mark.parametrize("vendor,provider,vram,tier", [
    ("nvidia", "CUDAExecutionProvider", "12000 MB", "strong-gpu"),
    ("amd", "ROCMExecutionProvider", "Unknown", "mid-gpu"),
    ("intel", "OpenVINOExecutionProvider", "Shared Memory", "igpu"),
])
def test_a_fresh_gpu_server_is_not_told_to_use_a_cpu_model(client, monkeypatch, vendor, provider, vram, tier):
    # "Load the recommended model" used to load FSRCNN, which OpenCV always runs on the CPU,
    # so the GPU never got a turn.
    from app import main
    _fresh_gpu_server(main, monkeypatch, vendor, provider, vram)
    rec = main.recommend_model()
    assert rec["tier"] == tier
    assert main.AVAILABLE_MODELS[rec["recommended_model"]]["type"] == "onnx"
    assert rec["hardware"]["gpu_usable"] and not rec["hardware"]["gpu_active"]


def test_a_gpu_that_failed_or_is_switched_off_gets_a_cpu_model(client, monkeypatch):
    from app import main
    _fresh_gpu_server(main, monkeypatch, "intel", "OpenVINOExecutionProvider")
    monkeypatch.setattr(main.state, "gpu_failed", True)
    assert main.recommend_model()["tier"] == "weak-cpu"
    monkeypatch.setattr(main.state, "gpu_failed", False)
    monkeypatch.setattr(main.state, "use_gpu", False)
    assert main.recommend_model()["tier"] == "weak-cpu"


@pytest.mark.parametrize("device_id,tier", [
    ("0x1912", "weak-cpu"),   # HD Graphics 530
    ("0x3185", "weak-cpu"),   # UHD Graphics 600 (Gemini Lake)
    ("0x4e61", "weak-cpu"),   # Jasper Lake
    ("0x9a49", "igpu"),       # Iris Xe (Tiger Lake)
    ("0x4c8a", "igpu"),       # UHD 750 (Rocket Lake)
    ("0x56a0", "igpu"),       # Arc A770
    ("", "igpu"),
])
def test_old_intel_graphics_keep_the_automatic_mode_on_light_models(client, monkeypatch, device_id, tier):
    from app import main
    _fresh_gpu_server(main, monkeypatch, "intel", "OpenVINOExecutionProvider")
    main.state.gpu_list[0]["device_id"] = device_id
    rec = main.recommend_model()
    assert (rec["recommended_model"], rec["tier"]) == ("nomosuni-compact-x2", tier)


def test_old_intel_graphics_calculate_slower_through_vulkan_than_the_cpu(client, monkeypatch):
    """An HD 530 needs four seconds for one 640x360 frame with the smallest ncnn model."""
    from app import main
    gpus = [{"name": "HD 530", "type": "intel", "device_id": "0x1912"}]
    _set_hw(main, ["VulkanComputeProvider", "CPUExecutionProvider"], gpus, "0 MB", 4)
    monkeypatch.setattr(main, "gpu_is_active", lambda: True)
    rec = main.recommend_model()
    assert (rec["recommended_model"], rec["tier"]) == ("fsrcnn-x2", "weak-cpu")
    assert "CPU" in rec["reason"]


@pytest.mark.parametrize("cores,tier", [(4, "weak-cpu"), (16, "strong-cpu")])
def test_vulkan_recommends_ncnn_but_rates_the_cpu_that_runs_onnx(client, monkeypatch, cores, tier):
    # With "mid-gpu" the plugin chose heavy ONNX models, which run on the CPU in this image.
    from app import main
    _set_hw(main, ["VulkanComputeProvider", "CPUExecutionProvider"], [{"name": "GPU", "type": "amd"}], "8000 MB", cores)
    monkeypatch.setattr(main, "gpu_is_active", lambda: True)
    rec = main.recommend_model()
    assert main.AVAILABLE_MODELS[rec["recommended_model"]]["type"] == "ncnn"
    assert rec["tier"] == tier
