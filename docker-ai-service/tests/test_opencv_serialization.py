"""A single OpenCV dnn_superres network cannot process two frames at once."""
import threading
import time
from concurrent.futures import ThreadPoolExecutor


def test_parallel_frames_do_not_overlap_on_the_shared_network(client, monkeypatch):
    from app import main

    class Network:
        def __init__(self):
            self.busy = threading.Lock()

        def upsample(self, image):
            assert self.busy.acquire(blocking=False), "two forwards entered the same OpenCV network"
            try:
                time.sleep(0.01)
                return image
            finally:
                self.busy.release()

    monkeypatch.setattr(main.state, "current_model", "fsrcnn-x2")
    monkeypatch.setattr(main.state, "current_model_type", "opencv")
    monkeypatch.setattr(main.state, "cv_model", Network())
    with ThreadPoolExecutor(4) as pool:
        assert list(pool.map(main.upscale_image_array, range(8))) == list(range(8))
