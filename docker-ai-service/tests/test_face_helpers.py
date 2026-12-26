"""Face-restore helper invariants (v1.8.3.5 hardening).

_feathered_mask is pure numpy, so its math runs for real; restore_faces_in_frame
is exercised on its no-model early-return path (the guard that keeps face
restore a strict no-op when no ONNX session is loaded). The `client` fixture is
required for both: importing app.main needs the mocked cv2/onnxruntime modules.
"""
import numpy as np


def test_feathered_mask_shape(client):
    from app import main
    mask = main._feathered_mask(64, 48)
    assert mask.shape == (64, 48, 1)
    assert mask.dtype == np.float32


def test_feathered_mask_center_is_one(client):
    from app import main
    mask = main._feathered_mask(64, 64)
    assert mask[32, 32, 0] == 1.0


def test_feathered_mask_corners_below_center(client):
    from app import main
    mask = main._feathered_mask(64, 64)
    center = mask[32, 32, 0]
    for corner in (mask[0, 0, 0], mask[0, -1, 0], mask[-1, 0, 0], mask[-1, -1, 0]):
        assert corner < center


def test_feathered_mask_values_in_unit_range(client):
    from app import main
    # Also cover the tiny-crop edge case where feather >= half the side length.
    for h, w in ((64, 64), (8, 8), (5, 96)):
        mask = main._feathered_mask(h, w)
        assert float(mask.min()) >= 0.0
        assert float(mask.max()) <= 1.0


def test_restore_faces_without_model_is_a_noop(client):
    from app import main
    main.state.face_restore_loaded = False
    main.state.face_restore_session = None
    img = np.random.randint(0, 255, size=(120, 160, 3), dtype=np.uint8)
    before = img.copy()
    out, count = main.restore_faces_in_frame(img)
    assert count == 0
    assert out is img          # early return hands back the same object
    assert np.array_equal(img, before)  # and never mutated it


# The plugin's switch for faces once did nothing for films: only a test photo went through it.
def _film_frame(client, monkeypatch, **form):
    from app import main
    calls = []

    def load(name):
        if name == "broken":
            raise ValueError("Unknown face-restore model")
        calls.append(f"load {name}")
        main.state.face_restore_model_name = name

    def restore(img, source=None, **_):
        calls.append(f"faces of {source.shape[0]} in {img.shape[0]}")
        return img, 1

    monkeypatch.setattr(main, "_require_api_token", lambda *_: None)
    monkeypatch.setattr(main, "load_face_restore_model", load)
    monkeypatch.setattr(main, "restore_faces_in_frame", restore)
    monkeypatch.setattr(main, "upscale_image_array", lambda source: np.zeros((40, 40, 3), np.uint8))
    monkeypatch.setattr(main, "_alpha_channel", lambda *_: None)
    monkeypatch.setattr(main.state, "face_restore_model_name", None)
    monkeypatch.setattr(main.state, "current_model", "fsrcnn-x2")
    monkeypatch.setattr(main.state, "current_model_type", "opencv")
    monkeypatch.setattr(main.state, "cv_model", object())
    monkeypatch.setattr(main.cv2, "imdecode", lambda *_: np.zeros((20, 20, 3), np.uint8))
    monkeypatch.setattr(main.cv2, "imencode", lambda kind, img: (True, np.zeros(3, np.uint8)))
    with client:
        answers = [client.post("/upscale", files={"file": ("f.bmp", b"x")}, data=form) for _ in range(2)]
    return calls, answers


def test_faces_of_a_film_are_restored_and_the_model_is_loaded_once(client, monkeypatch):
    calls, answers = _film_frame(client, monkeypatch, faces="gfpgan-v1.4")
    assert [a.status_code for a in answers] == [200, 200]
    assert calls == ["load gfpgan-v1.4"] + ["faces of 20 in 40"] * 2


def test_without_the_switch_no_face_is_touched(client, monkeypatch):
    calls, answers = _film_frame(client, monkeypatch)
    assert answers[0].status_code == 200 and calls == []


def test_a_face_model_that_does_not_load_ends_the_job_with_its_reason(client, monkeypatch):
    calls, answers = _film_frame(client, monkeypatch, faces="broken")
    assert answers[0].status_code == 400 and "Unknown face-restore model" in answers[0].text
