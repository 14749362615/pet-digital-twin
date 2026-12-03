"""Server-side adapters for Responses image input and Images edits."""

import base64
import binascii
import hashlib
import io
import json
import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Protocol

import httpx
from PIL import Image, ImageOps

from .analysis import SCHEMA, validate_analysis
from .catalog import ACTION_RELEASE, ROOT, STYLE, PromptBook


class ImageProvider(Protocol):
    def analyze(self, photos: list[Path], species: str) -> dict: ...

    def generate(
        self,
        kind: str,
        photos: list[Path],
        species: str,
        profile: dict,
        master: Path | None = None,
        references: list[Path] | None = None,
        action: str = "idle",
        direction: str = "right",
        language: str = "en",
    ) -> tuple[bytes, dict]: ...


def reference_payload(path: Path):
    """Drop EXIF and other metadata; keep the original file in private storage."""
    path = Path(path)
    if path.stat().st_size > 20 * 1024 * 1024:
        raise ValueError("Reference exceeds 20 MiB")
    with Image.open(path) as original:
        if (
            original.format not in ("PNG", "JPEG", "WEBP")
            or original.width * original.height > 24_000_000
        ):
            raise ValueError("Unsupported reference image or excessive resolution")
        if getattr(original, "n_frames", 1) != 1:
            raise ValueError("Reference must be a still image")
        image = ImageOps.exif_transpose(original)
        image.thumbnail((1536, 1536))
        has_alpha = "A" in image.getbands() or "transparency" in image.info
        output = io.BytesIO()
        if has_alpha:
            image.convert("RGBA").save(output, format="PNG")
            return output.getvalue(), "image/png", "png"
        image.convert("RGB").save(output, format="JPEG", quality=92)
        return output.getvalue(), "image/jpeg", "jpg"


@dataclass
class OpenAIProvider:
    api_key: str = field(repr=False)
    image_model: str
    vision_model: str
    size: str = "1024x1024"
    quality: str = "medium"
    timeout: float = 180.0
    transport: httpx.BaseTransport | None = field(default=None, repr=False)
    background: str = "transparent"

    @classmethod
    def from_env(cls):
        return cls(
            os.getenv("OPENAI_API_KEY", ""),
            os.getenv("OPENAI_IMAGE_MODEL", ""),
            os.getenv("OPENAI_VISION_MODEL", ""),
            os.getenv("OPENAI_IMAGE_SIZE", "1024x1024"),
            os.getenv("OPENAI_IMAGE_QUALITY", "medium"),
            float(os.getenv("OPENAI_TIMEOUT_SECONDS", "180")),
            background=os.getenv("OPENAI_IMAGE_BACKGROUND", "transparent"),
        )

    def _post(self, endpoint, model, **kwargs):
        if not self.api_key or not model:
            raise RuntimeError(
                "Configure OPENAI_API_KEY and the provider model for this operation"
            )
        with httpx.Client(
            base_url="https://api.openai.com/v1/",
            transport=self.transport,
            headers={"Authorization": f"Bearer {self.api_key}"},
            timeout=httpx.Timeout(self.timeout, connect=15),
        ) as client:
            response = client.post(endpoint, **kwargs)
            response.raise_for_status()
            payload = response.json()
            return payload, response.headers.get("x-request-id")

    @staticmethod
    def _record(model, prompt, book, request_id, result, inputs):
        return {
            "provider": "openai",
            "model": model,
            "prompt": prompt,
            "language": book.language,
            "promptVersion": book.version,
            "styleVersion": STYLE["version"],
            "actionVersion": ACTION_RELEASE["version"],
            "requestId": request_id,
            "inputHashes": [hashlib.sha256(buf).hexdigest() for buf in inputs],
            "usage": result.get("usage", {}),
        }

    def analyze(self, photos: list[Path], species: str, language=None) -> dict:
        if not 1 <= len(photos) <= 12 or species not in ("cat", "dog"):
            raise ValueError("One to twelve photographs of a cat or dog are required")
        book = PromptBook(language=language)
        prompt = book.render("analysis", species=species)
        content = [{"type": "input_text", "text": prompt}]
        buffers = []
        for photo in photos:
            data, mime, _ = reference_payload(photo)
            buffers.append(data)
            encoded = base64.b64encode(data).decode("ascii")
            content.append(
                {"type": "input_image", "image_url": f"data:{mime};base64,{encoded}"}
            )
        result, request_id = self._post(
            "responses",
            self.vision_model,
            json={
                "model": self.vision_model,
                "store": False,
                "input": [{"role": "user", "content": content}],
                "text": {
                    "format": {
                        "type": "json_schema",
                        "name": "photo_evidence",
                        "strict": True,
                        "schema": SCHEMA,
                    }
                },
            },
        )
        output = "".join(
            part.get("text", "")
            for item in result.get("output", [])
            for part in item.get("content", [])
            if part.get("type") == "output_text"
        )
        if not output:
            raise ValueError("Vision service returned no photo analysis")
        analysis = validate_analysis(json.loads(output), species, len(photos))
        analysis["generation"] = self._record(
            self.vision_model, prompt, book, request_id, result, buffers
        )
        return analysis

    def generate(
        self,
        kind: str,
        photos: list[Path],
        species: str,
        profile: dict,
        master: Path | None = None,
        references: list[Path] | None = None,
        action="idle",
        direction="right",
        language=None,
        *,
        repair_index=None,
        repair_sheet=None,
        issue=None,
        pose_reference=None,
    ) -> tuple[bytes, dict]:
        if not photos or len(photos) > 12:
            raise ValueError("Real source photographs are required")
        if self.background not in ("auto", "opaque", "transparent"):
            raise ValueError(
                "OPENAI_IMAGE_BACKGROUND must be auto, opaque or transparent"
            )
        if kind != "master" and master is None:
            raise ValueError("A confirmed master is required")
        if kind in ("animation", "repair") and not references:
            raise ValueError("Approved directional references are required")
        if kind == "repair" and (
            repair_sheet is None
            or type(repair_index) is not int
            or not 0 <= repair_index < 64
        ):
            raise ValueError(
                "A source sheet and valid frame index are required for repair"
            )
        book = PromptBook(language=language)
        prompt = book.compose(
            kind, species, profile, action, direction, repair_index, issue
        )
        paths = [
            *photos,
            *([master] if master else []),
            *(references or []),
            *([repair_sheet] if repair_sheet else []),
        ]
        # Multiple real photos, the approved master and views all serve distinct roles.
        roles = (
            ["photo"] * len(photos)
            + (["master"] if master else [])
            + ["view"] * len(references or [])
        )
        if repair_sheet:
            roles.append("source-sheet")
        if pose_reference:
            paths.append(pose_reference)
            roles.append("previous-clip-end")
            prompt += "\n" + book.render("poseGuide")
        paths.append(ROOT / "art-style" / STYLE["stylePlate"])
        roles.append("lighting-and-pixel-style-only")
        prompt += "\n" + STYLE["stylePlateRole"][book.language]
        prompt += "\n" + book.render(f"background_{self.background}")
        if len(paths) > 16:
            raise ValueError(
                "At most 16 reference images can be submitted together; use a four-view sheet"
            )
        prompt += "\n" + json.dumps({"orderedImageRoles": roles})
        files, buffers = [], []
        for index, path in enumerate(paths):
            data, mime, ext = reference_payload(path)
            buffers.append(data)
            files.append(("image[]", (f"{roles[index]}-{index}.{ext}", data, mime)))
        params = {
            "model": self.image_model,
            "size": self.size,
            "quality": self.quality,
            "background": self.background,
            "output_format": "png",
        }
        result, request_id = self._post(
            "images/edits",
            self.image_model,
            files=files,
            data={**params, "prompt": prompt},
        )
        try:
            encoded = result["data"][0]["b64_json"]
            if not isinstance(encoded, str) or len(encoded) > 42_000_000:
                raise ValueError
            image = base64.b64decode(encoded, validate=True)
            if not image.startswith(b"\x89PNG\r\n\x1a\n"):
                raise ValueError
        except (IndexError, KeyError, TypeError, ValueError, binascii.Error) as exc:
            raise ValueError("Image provider returned invalid PNG data") from exc
        record = self._record(
            self.image_model, prompt, book, request_id, result, buffers
        )
        record["parameters"] = params
        return image, record
