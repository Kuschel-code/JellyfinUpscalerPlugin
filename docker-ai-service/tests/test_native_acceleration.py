"""Provider contract tests use deterministic stand-ins, not an actual GPU."""
import asyncio
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import threading
import time
from types import SimpleNamespace

import pytest

CPU = "CPUExecutionProvider"
DML = "DmlExecutionProvider"
APPLE = "CoreMLExecutionProvider"


class Session:
    def __init__(self, providers, failure=None):
        self.providers = providers
        self.failure = failure

    def get_providers(self):
        return self.providers

    def get_inputs(self):
        return [SimpleNamespace(name="frame", shape=[1, 3, "h", "w"], type="tensor(float)")]

    def run(self, *args):
        if self.failure == "inference":
            raise RuntimeError("operator unsupported")
        if self.failure == "runtime":
            self.providers = [CPU]
        return []


def configure(monkeypatch, system, ep, *, override=True, failure=None, gpu=True):
    from app import main
    attempts = []

    def make_session(path, options=None, providers=None, provider_options=None):
        attempts.append((providers[0], options, provider_options))
        if providers[0] == CPU:
            return Session([CPU])
        if failure == "load":
            raise RuntimeError("invalid device")
        return Session([CPU] if failure == "silent" else providers, failure)

    monkeypatch.setattr(main.platform, "system", lambda: system)
    monkeypatch.setattr(main, "ONNX_AVAILABLE", True)
    monkeypatch.setattr(main, "ort", SimpleNamespace(
        SessionOptions=SimpleNamespace, GraphOptimizationLevel=SimpleNamespace(ORT_ENABLE_ALL=99),
        ExecutionMode=SimpleNamespace(ORT_SEQUENTIAL=17),
        get_available_providers=lambda: [ep, CPU], InferenceSession=make_session))
    monkeypatch.setattr(main.state, "use_gpu", gpu)
    monkeypatch.setattr(main.state, "gpu_device_id", 2)
    if override:
        monkeypatch.setenv("ONNX_PROVIDERS", f"{ep},{CPU}")
    else:
        monkeypatch.delenv("ONNX_PROVIDERS", raising=False)
    return main, attempts


def load(main):
    assert asyncio.run(main.load_onnx_model("native", {"scale": 2}, Path("test image.onnx")))


@pytest.mark.parametrize("override", [True, False])
@pytest.mark.parametrize("system,ep,backend", [("Windows", DML, "directml"), ("Darwin", APPLE, "apple")])
def test_native_session_and_diagnostics(client, monkeypatch, override, system, ep, backend):
    main, attempts = configure(monkeypatch, system, ep, override=override)
    load(main)
    aux = main._auxiliary_session(Path("face.onnx"))
    assert aux.get_providers()[0] == ep
    assert len(attempts) == 2
    for provider, options, provider_options in attempts:
        assert provider == ep
        if ep == DML:
            assert options.enable_mem_pattern is False
            assert options.execution_mode == 17
            assert provider_options == [{"device_id": 2}, {}]
        else:
            assert provider_options == [{}, {}]
    status = client.get("/status").json()
    assert status["using_gpu"] and status["active_providers"] == [ep, CPU]
    assert status["installed_onnx_providers"] == [ep, CPU]
    assert client.get("/recommend").json()["hardware"]["gpu_active"]
    doctor = client.get("/doctor").json()
    assert doctor["backend"] == backend
    checks = {c["check"]: c for c in doctor["checks"]}
    assert checks["device_passthrough"]["status"] == "ok"
    assert checks["gpu_provider_active"]["status"] == "ok"
    verify = client.get("/gpu-verify").json()
    assert verify["backend"] == backend and verify["inference_test"]["status"] == "ok"
    assert not verify["troubleshooting_tips"]
    if ep == DML:
        assert client.get("/gpus").json()["gpus"][0]["index"] == 2


@pytest.mark.parametrize("failure", ["silent", "inference", "load", "runtime"])
def test_failed_native_provider_is_not_reported_as_gpu(client, monkeypatch, failure):
    main, attempts = configure(monkeypatch, "Windows", DML, failure=failure)
    load(main)
    assert [a[0] for a in attempts] == [DML, CPU]
    status = client.get("/status").json()
    assert status["active_providers"] == [CPU] and not status["using_gpu"]
    assert "DirectML" in status["gpu_unavailable_reason"]
    assert not main.recommend_model()["hardware"]["gpu_active"]


@pytest.mark.parametrize("system,ep", [("Windows", DML), ("Darwin", APPLE)])
def test_cpu_preference_beats_explicit_native_provider(client, monkeypatch, system, ep):
    main, attempts = configure(monkeypatch, system, ep, gpu=False)
    load(main)
    assert not main.gpu_is_active()
    assert main._auxiliary_session(Path("aux.onnx")).get_providers() == [CPU]
    assert [a[0] for a in attempts] == [CPU, CPU]


def test_directml_serializes_calls_per_session(client):
    from app import main
    gate = threading.Barrier(6)
    busy = threading.Lock()

    def run(value):
        assert busy.acquire(blocking=False), "two Run calls overlapped"
        try:
            time.sleep(.005)
            return value
        finally:
            busy.release()

    session = main._DirectMLSession(SimpleNamespace(run=run))

    def worker(value):
        gate.wait(timeout=5)
        return session.run(value)

    with ThreadPoolExecutor(max_workers=6) as pool:
        assert list(pool.map(worker, range(6))) == list(range(6))


def test_override_cannot_bypass_failed_rocm_probe(client, monkeypatch):
    main, attempts = configure(monkeypatch, "Linux", "ROCMExecutionProvider")
    monkeypatch.setattr(main, "_probe_rocm_subprocess", lambda *_: "probe failed")
    monkeypatch.setattr(main, "_rocm_unavailable_reason", lambda: "AMD driver")
    load(main)
    assert [a[0] for a in attempts] == [CPU]
    assert "probe failed" in main.state.gpu_unavailable_reason


def test_vulkan_does_not_require_gpu_onnx_wheel(client, monkeypatch):
    main, _ = configure(monkeypatch, "Linux", CPU)
    main.state.current_model_type = "ncnn"
    main.state.providers = ["VulkanComputeProvider"]
    main.state.gpu_list = [{"name": "RX 5700", "type": "amd"}]  # not the card of the machine that runs the test
    checks = {c["check"]: c for c in client.get("/doctor").json()["checks"]}
    assert checks["onnx_provider_pkg"]["status"] == "ok"
    assert main.recommend_model()["recommended_model"].startswith("ncnn-")


@pytest.mark.parametrize("system", ["Windows", "Darwin", "Linux"])
def test_native_paths_and_token_store_use_same_config(client, monkeypatch, tmp_path, system):
    from app import runtime_paths, token_store
    for name in ("MODELS_DIR", "CONFIG_DIR", "STATIC_DIR", "XDG_DATA_HOME", "XDG_CONFIG_HOME", "XDG_CACHE_HOME"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setattr(runtime_paths, "PACKAGE_ROOT", tmp_path / "package")
    monkeypatch.setattr(runtime_paths.platform, "system", lambda: system)
    monkeypatch.setattr(Path, "home", lambda: tmp_path)
    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path / "Local Data"))
    for kind in ("models", "config", "cache"):
        assert runtime_paths.service_path(kind).is_relative_to(tmp_path)
    assert runtime_paths.service_path("static") == tmp_path / "package" / "static"
    assert token_store._config_path().parent == runtime_paths.service_path("config")
    monkeypatch.setenv("CONFIG_DIR", str(tmp_path / "custom config"))
    assert token_store._config_path().parent == tmp_path / "custom config"
