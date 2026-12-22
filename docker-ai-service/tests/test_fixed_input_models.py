"""Models that accept one input size only, such as realesrgan-x4-256.

The service sent them 512 px tiles, so every larger frame failed on the GPU and the CPU -
and this was the model it recommended for Intel and smaller NVIDIA/AMD cards.
"""
import asyncio

import numpy as np
import pytest

cv2 = pytest.importorskip("cv2")
from tests.test_ncnn_backend import service  # noqa: E402,F401
from types import SimpleNamespace  # noqa: E402


class FixedSession:
    """x4 nearest neighbour that rejects any input but 1x3xSIZExSIZE, like onnxruntime does."""

    def __init__(self, size):
        self.size, self.calls = size, 0

    def get_inputs(self):
        return [SimpleNamespace(name="x", type="tensor(float)", shape=[1, 3, self.size, self.size])]

    def get_outputs(self):
        return [SimpleNamespace(name="y")]

    def run(self, _, feed):
        assert feed["x"].shape == (1, 3, self.size, self.size), feed["x"].shape
        self.calls += 1
        return [feed["x"].repeat(4, axis=2).repeat(4, axis=3)]


@pytest.mark.parametrize("shape", [(48, 40), (64, 64), (90, 150), (200, 130)])
def test_every_frame_size_works(service, shape):  # noqa: F811
    app_main, _, _ = service
    img = np.random.default_rng(3).integers(0, 256, (*shape, 3), dtype=np.uint8)
    expected = img.repeat(4, axis=0).repeat(4, axis=1).astype(int)
    session = FixedSession(64)
    app_main.state.onnx_session, app_main.state.onnx_model_scale = session, 4
    before = app_main.ONNX_TILE_SIZE

    assert np.abs(app_main.upscale_with_onnx(img) - expected).max() <= 1
    live = asyncio.run(app_main.upscale_frame_realtime(img, session, {"model_type": "onnx", "scale": 4}))
    assert np.abs(live - expected).max() <= 1
    assert app_main.ONNX_TILE_SIZE == before      # other models keep the normal size


def test_no_tile_is_computed_twice(service):  # noqa: F811
    app_main, _, _ = service
    for length in range(1, 400):
        starts = app_main._tile_starts(length, 64, 32)
        assert len(set(starts)) == len(starts) and starts[0] == 0
        assert max(starts[-1] + 64, length) == max(64, length)
        assert all(b - a <= 32 for a, b in zip(starts, starts[1:]))
