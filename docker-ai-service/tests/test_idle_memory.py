"""ONNX Runtime keeps the memory of its largest run, so an idle service starts its model afresh."""
import time

import pytest

import app.main as main


@pytest.fixture
def loads(monkeypatch):
    calls = []

    async def load(name):
        calls.append(name)
        return True

    monkeypatch.setattr(main, "load_model", load)
    for name, value in dict(current_model="span-x2", current_model_type="onnx", providers=["CPUExecutionProvider"],
                            processing_count=0, total_jobs=7, jobs_at_memory_release=0,
                            model_last_used={"span-x2": time.time() - 301}).items():
        monkeypatch.setattr(main.state, name, value, raising=False)
    return calls


@pytest.mark.asyncio
async def test_memory_is_given_back_once_after_five_idle_minutes(loads):
    await main._release_idle_memory()
    await main._release_idle_memory()
    assert loads == ["span-x2"]


@pytest.mark.asyncio
@pytest.mark.parametrize("name,value", [
    ("model_last_used", {"span-x2": time.time() + 3600}),  # used a moment ago
    ("processing_count", 1),
    ("total_jobs", 0),  # loaded, never used
    ("current_model_type", "opencv"),
    ("providers", ["CUDAExecutionProvider", "CPUExecutionProvider"]),
    ("current_model", None),
])
async def test_a_model_in_use_or_on_a_gpu_stays_as_it_is(loads, monkeypatch, name, value):
    monkeypatch.setattr(main.state, name, value)
    await main._release_idle_memory()
    assert loads == []
