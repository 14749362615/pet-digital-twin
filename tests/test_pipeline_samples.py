"""Exercise real development image-tool outputs separately from geometric fixtures."""

import hashlib
import json
from io import BytesIO
from pathlib import Path

import pytest
from PIL import Image

from scripts.sample import verify_reviewed_clip
from twin.pipeline import process_animation

SAMPLES = Path(__file__).resolve().parents[1] / "resources" / "samples"


def test_accepted_versions_are_complete_and_checksum_valid():
    review = json.loads((SAMPLES / "qa.json").read_text(encoding="utf-8"))
    for pet, decision in review["pets"].items():
        for name in decision["accepted"]:
            bundle = SAMPLES / pet / "motions" / name
            manifest = json.loads(
                (bundle / "manifest.json").read_text(encoding="utf-8")
            )
            assert (
                manifest["petId"] == pet
                and name == f"{manifest['actionId']}-{manifest['direction']}"
            )
            for file, expected in manifest["sha256"].items():
                assert (
                    hashlib.sha256((bundle / file).read_bytes()).hexdigest() == expected
                )
            assert (bundle / manifest["originals"][0]).read_bytes() == (
                SAMPLES / pet / "sources" / f"{name}.png"
            ).read_bytes()
            assert (
                len(manifest["durationsMs"])
                == len(manifest["frames"])
                == manifest["frameCount"]
            )
            with Image.open(bundle / manifest["preview"]) as preview:
                assert preview.n_frames == manifest["frameCount"]
            assert not set(decision["accepted"]).intersection(decision["withheld"])


@pytest.mark.parametrize(
    "pet,species,action", [("chelsea", "cat", "walk"), ("beagle", "dog", "jump")]
)
def test_process_real_ai_source_matches_published_art(tmp_path, pet, species, action):
    base = SAMPLES / pet
    clip = action + "-right"
    source = base / "sources" / f"{clip}.png"
    m = process_animation(
        source,
        tmp_path / "bundle",
        pet_id=pet,
        species=species,
        action=action,
        reference=base / "master.png",
    )
    verify_reviewed_clip(
        base / "motions" / clip,
        m,
        (tmp_path / "bundle" / "atlas.png").read_bytes(),
        pet,
    )
    if action == "jump":
        heights = [frame["groundOffsetPx"] for frame in m["frames"]]
        assert heights[0] == heights[-1] == 0 and max(heights) > 16
    with Image.open(tmp_path / "bundle" / "atlas.png") as atlas:
        assert atlas.getpixel((0, 0))[3] == 0


def test_review_accepts_png_recompression_and_rejects_pixel_or_timing_changes():
    bundle = SAMPLES / "chelsea" / "motions" / "idle-right"
    m = json.loads((bundle / "manifest.json").read_bytes())
    m["petId"] = "target-pet"
    with Image.open(bundle / "atlas.png") as reference:
        picture = reference.convert("RGBA")

    def reencode():
        buf = BytesIO()
        picture.save(buf, format="PNG", compress_level=0)
        data = buf.getvalue()
        m["atlasSha256"] = m["sha256"]["atlas.png"] = hashlib.sha256(data).hexdigest()
        return data

    identical = reencode()
    assert identical != (bundle / "atlas.png").read_bytes()
    verify_reviewed_clip(bundle, m, identical, "target-pet")
    m["durationsMs"][0] += 1
    with pytest.raises(ValueError, match="metadata"):
        verify_reviewed_clip(bundle, m, identical, "target-pet")
    m["durationsMs"][0] -= 1
    picture.putpixel((0, 0), (4, 3, 2, 1))
    altered = reencode()
    with pytest.raises(ValueError, match="RGBA pixels"):
        verify_reviewed_clip(bundle, m, altered, "target-pet")
    with pytest.raises(ValueError, match="checksum"):
        verify_reviewed_clip(bundle, m, identical, "target-pet")
