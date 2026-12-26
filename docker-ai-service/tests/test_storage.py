"""A data folder the service may not write to.

TrueNAS runs an app as user 568, the image runs as another one, so a mounted dataset is
often closed to the service. Every model download then failed with "Failed to download
model" and the setup doctor said nothing about it.
"""
import os
from unittest.mock import patch

import pytest

pytestmark = pytest.mark.skipif(getattr(os, "geteuid", lambda: 0)() == 0,
                                reason="root may write everywhere")


@pytest.fixture(autouse=True)
def _disable_auth():
    with patch.dict(os.environ, {"API_TOKEN": "disable"}):
        yield


@pytest.fixture
def locked(client):
    """Close a data folder for writing and open it again afterwards."""
    closed = []

    def lock(folder):
        folder.chmod(0o500)
        closed.append(folder)
    yield lock
    for folder in closed:
        folder.chmod(0o700)


@pytest.fixture
def no_network(client, monkeypatch):
    """Write the file as the real download does, without fetching anything."""
    from app import main

    async def stream(url, temp_path, progress_cb=None):
        with open(temp_path, "wb") as f:
            f.write(b"model")
    monkeypatch.setattr(main, "_stream_to_file", stream)


def storage(client):
    return next((c for c in client.get("/doctor").json()["checks"] if c["check"] == "storage"), None)


def test_doctor_says_that_models_cannot_be_saved_and_how_to_fix_it(client, locked):
    from app import main
    locked(main.MODELS_DIR)
    check = storage(client)
    assert check["status"] == "fail", check
    assert str(main.MODELS_DIR) in check["detail"]
    assert f"uid {os.geteuid()}" in check["detail"]
    assert "chown" in check["fix"] and "user:" in check["fix"], check


def test_doctor_only_warns_when_api_keys_cannot_be_saved(client, locked):
    from app import main
    locked(main.CONFIG_DIR)
    check = storage(client)
    assert check["status"] == "warn", check
    assert str(main.CONFIG_DIR) in check["detail"]


def test_doctor_has_nothing_to_complain_about_writable_folders(client):
    check = storage(client)
    assert check["status"] == "ok" and check["fix"] is None, check


def test_doctor_accepts_a_folder_that_is_created_on_first_use(client, monkeypatch, tmp_path, locked):
    from app import main
    monkeypatch.setattr(main, "CONFIG_DIR", tmp_path / "later" / "config")
    assert storage(client)["status"] == "ok"
    locked(tmp_path)
    assert storage(client)["status"] == "warn"


@pytest.mark.parametrize("route", ["/models/download", "/models/load"])
def test_a_failed_download_names_the_locked_folder(client, locked, no_network, route):
    from app import main
    locked(main.MODELS_DIR)
    reply = client.post(route, data={"model_name": "fsrcnn-x2"})
    assert reply.status_code == 500
    assert str(main.MODELS_DIR) in reply.json()["detail"], reply.json()
    assert "chown" in reply.json()["detail"], reply.json()


def test_a_failed_download_names_the_reason(client, monkeypatch):
    from app import main

    async def stream(url, temp_path, progress_cb=None):
        raise RuntimeError("404 Not Found for url")
    monkeypatch.setattr(main, "_stream_to_file", stream)
    assert "404 Not Found" in client.post("/models/load", data={"model_name": "fsrcnn-x2"}).json()["detail"]


def test_a_background_download_names_the_reason(client, locked, no_network):
    import time

    from app import main
    locked(main.MODELS_DIR)
    job = client.post("/models/download-async", data={"model_name": "fsrcnn-x2"}).json()["job_id"]
    for _ in range(60):
        state = client.get(f"/models/download-status/{job}").json()
        if state["status"] == "failed":
            break
        time.sleep(0.05)
    assert "chown" in (state["error"] or ""), state


def test_a_model_that_does_not_load_says_why(client, monkeypatch):
    from app import main
    main.get_model_path("fsrcnn-x2").write_bytes(b"broken")

    async def load(name):
        main.state.last_load_error = "Protobuf parsing failed"
        return False
    monkeypatch.setattr(main, "load_model", load)
    detail = client.post("/models/load", data={"model_name": "fsrcnn-x2"}).json()["detail"]
    assert "Protobuf parsing failed" in detail


def test_no_advice_names_an_image_that_does_not_exist(client, monkeypatch):
    """NVIDIA is the plain tag: docker7-nvidia was never published."""
    from app import main
    monkeypatch.setattr(main, "_detect_backend", lambda: "nvidia")
    monkeypatch.setattr(main.state, "providers", ["CPUExecutionProvider"])
    monkeypatch.setattr(main.state, "use_gpu", True)
    monkeypatch.setattr(main.ort, "get_available_providers", lambda: ["CPUExecutionProvider"])
    fixes = " ".join(c["fix"] or "" for c in client.get("/doctor").json()["checks"])
    assert "docker7" in fixes
    assert "docker7-nvidia" not in fixes and "docker7-<nvidia" not in fixes, fixes
