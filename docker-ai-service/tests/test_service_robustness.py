"""Slots, circuit breaker, cleanup and transparency: failures that outlived the request causing them."""
import asyncio
import os
import time
from types import SimpleNamespace

import numpy as np
import pytest


@pytest.fixture
def main(client, monkeypatch):
    from app import main as module
    monkeypatch.setenv("API_TOKEN", "disable")
    module.state.current_model = "test-sr"
    module.state.cv_model = object()
    return module


# --- /upscale-stream -------------------------------------------------------

def _run_stream(main, receive, send):
    from fastapi import Request
    scope = {"type": "http", "method": "POST", "path": "/upscale-stream", "query_string": b"",
             "asgi": {"spec_version": "2.0"},
             "headers": [(b"x-frame-width", b"2"), (b"x-frame-height", b"2")]}

    async def call():
        main._upscale_semaphore = asyncio.Semaphore(1)
        response = await main.upscale_stream(Request(scope, receive))
        assert main._upscale_semaphore._value == 0
        try:
            await response(scope, receive, send)
        except BaseException:
            pass
        return main._upscale_semaphore._value

    return asyncio.run(call())


def test_a_viewer_who_leaves_mid_stream_gives_the_slot_back(main, monkeypatch):
    async def echo(frame, session, local):
        return frame
    monkeypatch.setattr(main, "upscale_frame_realtime", echo)
    messages = [{"type": "http.request", "body": bytes(12), "more_body": True}, {"type": "http.disconnect"}]

    async def receive():
        return messages.pop(0) if messages else {"type": "http.disconnect"}

    async def send(message):
        pass

    before = main.state.processing_count
    assert _run_stream(main, receive, send) == 1
    assert main.state.processing_count == before


def test_the_slot_is_returned_even_when_the_stream_never_starts(main):
    async def receive():
        return {"type": "http.disconnect"}

    async def send(message):
        raise OSError("client is gone")

    assert _run_stream(main, receive, send) == 1


# --- circuit breaker -------------------------------------------------------

def test_broken_images_do_not_open_the_circuit(client, main, monkeypatch):
    monkeypatch.setattr(main.cv2, "imdecode", lambda *_: None)
    for _ in range(main.state.circuit_breaker_threshold + 2):
        assert client.post("/upscale", files={"file": ("a.png", b"not an image")}).status_code == 413
        assert client.post("/upscale-hdr", files={"file": ("a.png", b"not an image")},
                           data={"transfer": "smpte2084", "primaries": "bt2020"}).status_code == 422
    assert not main.state.circuit_open
    assert main.state.consecutive_failures == 0


def test_a_failing_model_still_opens_it(client, main, monkeypatch):
    def broken(_):
        raise RuntimeError("inference failed")
    monkeypatch.setattr(main, "upscale_image", broken)
    for _ in range(main.state.circuit_breaker_threshold):
        assert client.post("/upscale", files={"file": ("a.png", b"x")}).status_code == 500
    assert main.state.circuit_open


# --- /models/cleanup -------------------------------------------------------

@pytest.fixture
def folder(main):
    def put(name, age_days=90):
        path = main.MODELS_DIR / name
        path.write_bytes(b"x")
        stamp = time.time() - age_days * 86400
        os.utime(path, (stamp, stamp))
        return path

    catalog = [k for k, v in main.AVAILABLE_MODELS.items()
               if v.get("url") and v.get("type") == "onnx" and v.get("available") is not False]
    main.AVAILABLE_MODELS["my-import"] = {"type": "onnx", "url": "", "custom": True}
    yield SimpleNamespace(put=put, catalog=catalog)
    main.AVAILABLE_MODELS.pop("my-import", None)


def test_cleanup_after_a_restart_keeps_fresh_imported_and_unknown_files(client, main, folder):
    stale, fresh, face, detector = folder.catalog[:4]
    main.state.model_last_used = {}  # what a restart leaves
    main.state.face_restore_model_name = face
    main.state.detector_model_name = detector
    files = {name: folder.put(name, age) for name, age in [
        (f"{stale}.onnx", 90), (f"{fresh}.onnx", 1), (f"{face}.onnx", 90), (f"{detector}.onnx", 90),
        ("my-import.onnx", 90), ("my-import.custom.json", 90), ("notes.txt", 90)]}

    planned = client.post("/models/cleanup?max_age_days=30&dry_run=true").json()
    assert [m["name"] for m in planned["to_delete"]] == [f"{stale}.onnx"]
    assert all(path.exists() for path in files.values())

    assert client.post("/models/cleanup?max_age_days=30&dry_run=false").json()["deleted_count"] == 1
    assert {name for name, path in files.items() if not path.exists()} == {f"{stale}.onnx"}


def test_cleanup_keeps_a_model_used_since_the_download(client, main, folder):
    name = folder.catalog[0]
    path = folder.put(f"{name}.onnx", 90)
    main.state.model_last_used = {name: time.time()}
    client.post("/models/cleanup?max_age_days=30&dry_run=false")
    assert path.exists()


# --- transparency ---------------------------------------------------------

def _png(color_type):
    from app.hdr_contract import PNG_SIGNATURE
    return PNG_SIGNATURE + b"\0\0\0\rIHDR" + bytes(8) + bytes([8, color_type])


def test_the_alpha_channel_of_a_png_is_read(main, monkeypatch):
    image = np.full((4, 6, 4), 255, np.uint8)
    image[:2, :, 3] = 0
    monkeypatch.setattr(main.cv2, "imdecode", lambda *_: image)
    assert (main._alpha_channel(_png(6), 4, 6) == image[:, :, 3]).all()
    assert main._alpha_channel(_png(6), 6, 4) is None, "rotated by EXIF: shapes differ"
    image[:, :, 3] = 255
    assert main._alpha_channel(_png(6), 4, 6) is None, "opaque images stay three-channel"


def test_a_video_frame_is_not_decoded_a_second_time(main, monkeypatch):
    monkeypatch.setattr(main.cv2, "imdecode", lambda *_: pytest.fail("decoded twice"))
    assert main._alpha_channel(_png(2), 4, 6) is None
    assert main._alpha_channel(_png(3), 4, 6) is None
    assert main._alpha_channel(b"\xff\xd8\xff" + bytes(40), 4, 6) is None


# --- float16 ---------------------------------------------------------------

class _Session:
    def __init__(self, kind):
        self.kind, self.seen = kind, []

    def get_inputs(self):
        return [SimpleNamespace(name="x", type=self.kind, shape=[1, 3, "h", "w"])]

    def get_outputs(self):
        return [SimpleNamespace(name="y")]

    def run(self, _, inputs):
        blob = inputs["x"]
        self.seen.append((blob.dtype, blob.shape))
        return [np.repeat(np.repeat(blob, 2, axis=2), 2, axis=3)]


@pytest.mark.parametrize("kind, dtype", [("tensor(float)", np.float32), ("tensor(float16)", np.float16)])
def test_the_stream_path_follows_the_model_not_the_gpu(main, monkeypatch, kind, dtype):
    monkeypatch.setattr(main.cv2, "cvtColor", lambda image, _: image)
    main.state.use_fp16 = kind == "tensor(float)"  # the opposite of what the model takes
    session = _Session(kind)
    frame = np.zeros((5, 7, 3), np.uint8)
    out = asyncio.run(main.upscale_frame_realtime(
        frame, session, {"model_type": "onnx", "scale": 2, "even_input": True}))
    assert session.seen == [(dtype, (1, 3, 6, 8))]
    assert out.shape == (10, 14, 3)
