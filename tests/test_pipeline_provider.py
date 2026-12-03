"""Wire-format tests use a labeled transport double, without external calls."""

import base64
import json

import httpx
import pytest
from PIL import Image

from twin.generation import OpenAIProvider
from twin.generation.analysis import FEATURES


@pytest.mark.parametrize("background", ["transparent", "opaque", "auto"])
def test_official_edit_protocol_and_lineage(tmp_path, monkeypatch, background):
    photo = tmp_path / "fake-input.png"
    Image.new("RGBA", (22, 22), "red").save(photo)
    png = photo.read_bytes()
    requests = []

    def respond(request):
        requests.append(request)
        assert request.url.path == "/v1/images/edits"
        assert request.headers["Authorization"] == "Bearer test-token"
        body = request.read()
        assert body.count(b'name="image[]"') == 4
        assert b"orderedImageRoles" in body
        assert b'name="background"\r\n\r\n' + background.encode() + b"\r\n" in body
        if background in ("opaque", "auto"):
            assert b"#00FF66" in body
        return httpx.Response(
            200,
            headers={"x-request-id": "fixture-id"},
            json={
                "data": [{"b64_json": base64.b64encode(png).decode()}],
                "usage": {"input_tokens": 123},
            },
        )

    monkeypatch.setenv("OPENAI_API_KEY", "test-token")
    monkeypatch.setenv("OPENAI_IMAGE_MODEL", "fixture-image")
    monkeypatch.setenv("OPENAI_IMAGE_BACKGROUND", background)
    provider = OpenAIProvider.from_env()
    provider.transport = httpx.MockTransport(respond)
    generated, record = provider.generate(
        "animation", [photo], "cat", {}, photo, [photo], action="walk"
    )
    assert generated == png and record["usage"]["input_tokens"] == 123
    assert record["requestId"] == "fixture-id" and len(record["inputHashes"]) == 4
    assert record["parameters"]["background"] == background
    with pytest.raises(ValueError, match="confirmed master"):
        provider.generate("animation", [photo], "cat", {})
    with pytest.raises(ValueError, match="photographs"):
        provider.generate("master", [], "cat", {})
    assert len(requests) == 1
    assert "test-token" not in repr(provider)


def test_vision_rejects_mismatched_subjects_and_preserves_unknown(tmp_path):
    path = tmp_path / "fake.jpg"
    Image.new("RGB", (30, 30), "white").save(path)

    def respond(request):
        content = json.loads(request.read())
        assert request.url.path == "/v1/responses" and content["store"] is False
        assert content["input"][0]["content"][1]["image_url"].startswith(
            "data:image/jpeg;base64,"
        )
        assert content["text"]["format"]["strict"] is True
        analysis = {
            "species": "dog",
            "usable": True,
            "samePet": "no",
            "warnings": [],
            "unknown": ["leftMarkings"],
            "features": dict.fromkeys(FEATURES),
            "photos": [{"isPhotograph": True, "animalCount": 1}],
        }
        return httpx.Response(
            200,
            json={
                "output": [
                    {"content": [{"type": "output_text", "text": json.dumps(analysis)}]}
                ]
            },
        )

    provider = OpenAIProvider(
        "test", "image", "vision", transport=httpx.MockTransport(respond)
    )
    result = provider.analyze([path], "cat")
    assert (
        not result["usable"]
        and result["features"] == {}
        and result["unknown"] == ["leftMarkings"]
    )
    assert result["generation"]["model"] == "vision" and result["warnings"]
