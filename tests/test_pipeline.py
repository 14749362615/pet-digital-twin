"""Small synthetic geometry fixtures test the asset processor independently of AI."""

import hashlib
import json

import pytest
from PIL import Image, ImageDraw

from twin.generation import ACTIONS, PromptBook, action_spec
from twin.pipeline import (
    process_animation,
    repair_animation,
    split_reference_views,
    validate_reference,
)
from twin.pipeline.ingest import extract_sprite


def cell(y=36, shade=40):
    image = Image.new("RGBA", (48, 48))
    draw = ImageDraw.Draw(image)
    draw.rectangle((13, y - 13, 33, y), fill=(shade, 86, 52, 255))
    return image


def sheet(path, positions=(36, 32, 27, 36)):
    image = Image.new("RGBA", (96, 96))
    for i, y in enumerate(positions):
        image.paste(cell(y, 44 + 10 * i), (i % 2 * 48, i // 2 * 48))
    image.save(path)


def build(source, target, action="idle", **kwargs):
    return process_animation(
        source,
        target,
        pet_id="fixture",
        action=action,
        species="cat",
        columns=2,
        rows=2,
        frame_count=4,
        **kwargs,
    )


def test_jump_elevation_ground_pivot_and_checksums(tmp_path):
    source = tmp_path / "fixture.png"
    sheet(source)
    bundle = tmp_path / "bundle"
    m = build(source, bundle, "jump")
    assert m["frames"][2]["groundOffsetPx"] > m["frames"][1]["groundOffsetPx"] > 0
    assert m["frames"][0]["groundOffsetPx"] == m["frames"][3]["groundOffsetPx"] == 0
    assert m["pivotY"] == 1 - m["groundLine"] / m["frameHeight"]
    for name, sha in m["sha256"].items():
        assert hashlib.sha256((bundle / name).read_bytes()).hexdigest() == sha
    with Image.open(bundle / "preview.gif") as gif:
        assert gif.n_frames == 4 and "loop" not in gif.info
        assert gif.convert("RGBA").getpixel((0, 0))[3] == 0
    assert json.loads((bundle / "manifest.json").read_bytes()) == m
    with pytest.raises(FileExistsError):
        build(source, bundle)


def test_gif_keeps_varied_timing_and_loop(tmp_path):
    source = tmp_path / "input.gif"
    cells = [cell(36, int(shade)) for shade in (32, 60, 84, 110)]
    cells[0].save(
        source,
        save_all=True,
        append_images=cells[1:],
        duration=[80, 120, 110, 150],
        loop=0,
    )
    bundle = tmp_path / "result"
    m = build(source, bundle)
    assert m["durationsMs"] == [80, 120, 110, 150] and m["loopCount"] == 0
    with Image.open(bundle / "preview.gif") as preview:
        times = []
        for i in range(preview.n_frames):
            preview.seek(i)
            times.append(preview.info["duration"])
        assert times == m["durationsMs"] and preview.info["loop"] == 0


def test_background_only_removes_connected_fill():
    image = Image.new("RGB", (48, 48), "white")
    draw = ImageDraw.Draw(image)
    draw.rectangle((8, 8, 40, 40), fill="black")
    draw.rectangle((16, 16, 30, 30), fill="white")
    rgba = extract_sprite(image)
    assert rgba.getpixel((0, 0))[3] == 0 and rgba.getpixel((20, 20))[3] == 255
    # Near-opaque alpha produced by some image editors can still cover a white matte.
    matte = image.convert("RGBA")
    matte.putalpha(231)
    recovered = extract_sprite(matte)
    assert recovered.getpixel((0, 0))[3] == 0 and recovered.getpixel((20, 20))[3] == 255


def test_pose_guide_sets_physical_scale(tmp_path):
    source, guide = tmp_path / "source.png", tmp_path / "guide.png"
    sheet(source)
    pose = Image.new("RGBA", (128, 128))
    ImageDraw.Draw(pose).rectangle((49, 91, 78, 110), fill="black")
    pose.save(guide)
    m = build(source, tmp_path / "result", pose_reference=guide)
    assert (m["frames"][0]["width"], m["frames"][0]["height"]) == (30, 20)


def test_repeated_guides_do_not_anchor_airborne_subjects(tmp_path):
    path = tmp_path / "guide.png"
    image = Image.new("RGBA", (96, 96))
    for i, y in enumerate((36, 29, 22, 36)):
        one = cell(y - 3)
        draw = ImageDraw.Draw(one)
        draw.rectangle((14, y - 4, 17, y), fill=(40, 86, 52, 255))
        draw.rectangle((28, y - 4, 31, y), fill=(40, 86, 52, 255))
        draw.rectangle((5, 37, 42, 38), fill=(43, 39, 32, 255))
        image.paste(one, (48 * (i % 2), 48 * (i // 2)))
    image.save(path)
    out = tmp_path / "clean"
    result = build(path, out, "jump")
    report = json.loads((out / "quality.json").read_text(encoding="utf-8"))
    assert report["removedGroundLines"] == [0, 1, 2, 3]
    assert result["frames"][2]["groundOffsetPx"] > 30


def test_blank_frames_rejected_and_bad_grid_rejected(tmp_path):
    src = tmp_path / "broken.png"
    Image.new("RGBA", (100, 100)).save(src)
    out = tmp_path / "out"
    with pytest.raises(ValueError, match="Empty frame"):
        build(src, out)
    assert not out.exists()
    with pytest.raises(ValueError, match="grid"):
        process_animation(
            src, out, pet_id="fixture", species="dog", action="idle", columns=0
        )


def test_repair_preserves_every_other_frame_and_private_original(tmp_path):
    src, prior, dest = tmp_path / "input.png", tmp_path / "prior", tmp_path / "next"
    sheet(src)
    old = build(src, prior)
    replacement = tmp_path / "new.png"
    cell(shade=199).save(replacement)
    m = repair_animation(
        prior,
        replacement,
        dest,
        index=2,
        version=2,
        pet_id="fixture",
        species="cat",
        action="idle",
    )
    assert m["repair"]["baseAtlasSha256"] == old["atlasSha256"]
    assert (
        m["sha256"]["raw-repair.png"]
        == hashlib.sha256(replacement.read_bytes()).hexdigest()
    )
    assert [
        m["sha256"][f["file"]] == old["sha256"][f["file"]] for f in old["frames"]
    ] == [True, True, False, True]
    assert src.read_bytes() == (prior / "raw-original.png").read_bytes()
    with pytest.raises(ValueError, match="different clip"):
        repair_animation(
            prior,
            replacement,
            tmp_path / "wrong",
            index=1,
            pet_id="another",
            species="cat",
            action="idle",
        )


def test_numbered_sequence_and_multi_view(tmp_path):
    folder = tmp_path / "source"
    folder.mkdir()
    for i in (10, 2, 1, 7):
        cell(shade=i).save(folder / f"frame-{i}.png")
    result = build(folder, tmp_path / "bundle")
    assert result["sourceType"] == "sequence"
    assert (tmp_path / "bundle" / result["originals"][1]).read_bytes() == (
        folder / "frame-2.png"
    ).read_bytes()
    views = tmp_path / "views.png"
    sheet(views)
    paths = split_reference_views(views, tmp_path / "plates")
    assert (
        list(paths) == ["front", "back", "left", "right"]
        and len({p.read_bytes() for p in paths.values()}) == 4
    )
    assert validate_reference(views, multi=True)["status"] == "pass"


def test_all_prompts_species_and_pose_routes():
    assert "curl_up" in action_spec("cat", "lie_down")["allowedNext"]
    assert "wake_up" in action_spec("dog", "sleep")["allowedNext"]
    assert "walk" in action_spec("dog", "stand_up")["allowedNext"]
    with pytest.raises(ValueError):
        action_spec("dog", "knead")
    for species in ("cat", "dog"):
        for lang in ("en", "zh"):
            book = PromptBook(language=lang)
            for action, spec in ACTIONS.items():
                if spec["species"] not in ("both", species):
                    continue
                prompt = book.compose(
                    "animation", species, {"mark": "bicolor"}, action, "left"
                )
                assert spec["description"][lang] in prompt and "bicolor" in prompt
