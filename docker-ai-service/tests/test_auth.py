"""Tests for API token enforcement — secure-by-default when API_TOKEN not set."""
import io
import os
import numpy as np
from PIL import Image
from unittest.mock import patch, AsyncMock


def _make_png() -> bytes:
    img = Image.fromarray(np.zeros((64, 64, 3), dtype=np.uint8))
    buf = io.BytesIO()
    img.save(buf, format="PNG")
    return buf.getvalue()


def test_health_always_public_no_token_needed(client):
    """Health endpoint must never require a token."""
    with patch.dict(os.environ, {"API_TOKEN": "secret"}):
        resp = client.get("/health")
        assert resp.status_code == 200


def test_wrong_token_returns_403_on_models_download(client):
    """Protected endpoint with wrong token must return 403."""
    with patch.dict(os.environ, {"API_TOKEN": "correct_token"}):
        resp = client.post(
            "/models/download",
            data={"model_name": "realesrgan-x4"},
            headers={"x-api-token": "wrong_token"},
        )
        assert resp.status_code == 403, f"expected 403, got {resp.status_code}: {resp.text}"


def test_missing_token_returns_403_when_env_set(client):
    """No token header when API_TOKEN is configured must return 403."""
    with patch.dict(os.environ, {"API_TOKEN": "secret123"}):
        resp = client.post("/models/download", data={"model_name": "realesrgan-x4"})
        assert resp.status_code == 403


def test_correct_token_passes_auth(client, monkeypatch):
    """Exercise auth and the endpoint without downloading real model weights."""
    from app import main
    download = AsyncMock(return_value=True)
    monkeypatch.setattr(main, 'download_model', download)
    with patch.dict(os.environ, {"API_TOKEN": "secret123"}):
        resp = client.post(
            "/models/download",
            data={"model_name": "realesrgan-x4"},
            headers={"x-api-token": "secret123"},
        )
        assert resp.status_code == 200
        download.assert_awaited_once_with('realesrgan-x4')


def test_no_token_env_rejects_requests(client):
    """When API_TOKEN env var absent, requests are rejected (secure-by-default)."""
    env = {k: v for k, v in os.environ.items() if k != "API_TOKEN"}
    with patch.dict(os.environ, env, clear=True):
        resp = client.post("/models/download", data={"model_name": "realesrgan-x4"})
        assert resp.status_code == 403


def test_disable_token_skips_auth(client, monkeypatch):
    """API_TOKEN=disable explicitly opts out of auth."""
    from app import main
    download = AsyncMock(return_value=True)
    monkeypatch.setattr(main, 'download_model', download)
    with patch.dict(os.environ, {"API_TOKEN": "disable"}):
        resp = client.post("/models/download", data={"model_name": "realesrgan-x4"})
        assert resp.status_code == 200
        download.assert_awaited_once_with('realesrgan-x4')


def test_upscale_without_model_returns_400_not_403(client):
    """/upscale without loaded model returns 400, not 403 (with auth disabled)."""
    with patch.dict(os.environ, {"API_TOKEN": "disable"}):
        png = _make_png()
        resp = client.post(
            "/upscale",
            files={"file": ("test.png", io.BytesIO(png), "image/png")},
            data={"scale": "2"},
        )
        assert resp.status_code == 400
        assert "model" in resp.json()["detail"].lower()


# What a visitor without a token may see: whether the service runs, what hardware it found and how to
# repair it. site/security.html names this list. Everything else checks the token.
OPEN_ROUTES = {
    "/", "/health", "/health/detailed", "/status", "/hardware", "/recommend", "/gpus", "/gpu-verify",
    "/doctor", "/models", "/models/disk-usage", "/models/import-catalog", "/metrics",
}


def test_every_other_route_checks_the_token(client):
    import inspect
    from app import main
    open_routes = {route.path for route in main.app.routes
                   if getattr(route, "endpoint", None) and route.endpoint.__module__ == main.__name__
                   and "_require_api_token(" not in inspect.getsource(route.endpoint)}
    assert open_routes == OPEN_ROUTES


def test_logs_need_the_token(client):
    with patch.dict(os.environ, {"API_TOKEN": "secret123"}):
        assert client.get("/logs/recent").status_code == 403
        assert client.get("/logs/stream").status_code == 403
        answer = client.get("/logs/recent", headers={"X-Api-Token": "secret123"})
        assert answer.status_code == 200 and "entries" in answer.json()
