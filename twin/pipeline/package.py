"""Publish complete immutable animation bundles from grid, GIF or frame inputs."""

import hashlib
import json
import math
import os
import shutil
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory

from PIL import Image

from twin.generation.catalog import ACTION_RELEASE, DIRECTIONS, STYLE, action_spec

from .ingest import (
    extract_frames,
    extract_sprite,
    grid_cells,
    numbered_frames,
    read_still,
    remove_repeated_ground_lines,
)
from .quality import boxes_for, inspect_frames, normalize


def digest(path):
    with Path(path).open("rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


def save_json(path, data):
    Path(path).write_text(
        json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


@contextmanager
def publication(output):
    output = Path(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    if output.exists() and (not output.is_dir() or any(output.iterdir())):
        raise FileExistsError(
            "Animation version must be published into a new or empty directory"
        )
    with TemporaryDirectory(prefix=".twin-", dir=output.parent) as temporary:
        stage = Path(temporary) / "bundle"
        stage.mkdir()
        yield stage
        if output.exists():
            # rmdir only succeeds while the destination is still empty.
            output.rmdir()
        os.rename(stage, output)


def gif_frame(frame):
    # Reserve palette index 255 for transparent pixels. A light pet and a light
    # background may have identical RGB values but must retain distinct alpha.
    result = frame.convert("RGB").quantize(colors=255, dither=Image.Dither.NONE)
    colors = list(result.getpalette() or [])
    result.putpalette((colors + [0] * 768)[:768])
    result.paste(255, mask=frame.getchannel("A").point(lambda a: 255 if a < 128 else 0))
    result.info["transparency"] = 255
    return result


def write_bundle(
    stage,
    frames,
    times,
    spec,
    *,
    raw_paths,
    quality,
    transforms,
    columns,
    pet_id,
    action,
    species,
    version,
    direction,
    source_type,
    repair=None,
):
    rows = math.ceil(len(frames) / columns)
    size = STYLE["frameSize"]
    atlas = Image.new("RGBA", (columns * size, rows * size))
    frame_folder = stage / "frames"
    frame_folder.mkdir()
    metadata = []
    for index, frame in enumerate(frames):
        filename = f"frames/{index:03d}.png"
        frame.save(stage / filename, format="PNG")
        x, y = index % columns * size, index // columns * size
        atlas.paste(frame, (x, y))
        metadata.append(
            {
                "index": index,
                "file": filename,
                "durationMs": times[index],
                "rect": [x, y, size, size],
                **transforms[index],
            }
        )
    atlas.save(stage / "atlas.png")
    preview = [gif_frame(frame) for frame in frames]
    repeats = {}
    if spec["loopMode"] == "loop":
        repeats = {"loop": 0}
    elif spec["loopCount"] > 1:
        repeats = {"loop": spec["loopCount"] - 1}
    preview[0].save(
        stage / "preview.gif",
        save_all=True,
        append_images=preview[1:],
        duration=times,
        disposal=2,
        optimize=False,
        transparency=255,
        **repeats,
    )
    save_json(stage / "quality.json", quality)
    checksums = {
        p.relative_to(stage).as_posix(): digest(p)
        for p in sorted(stage.rglob("*"))
        if p.is_file()
    }
    ground = STYLE["groundLine"]
    manifest = {
        "schemaVersion": 1,
        "petId": pet_id,
        "species": species,
        "actionId": action,
        "version": version,
        "direction": direction,
        "styleVersion": STYLE["version"],
        "actionVersion": ACTION_RELEASE["version"],
        "frameCount": len(frames),
        "columns": columns,
        "rows": rows,
        "frameWidth": size,
        "frameHeight": size,
        "pivotX": 0.5,
        "pivotY": (size - ground) / size,
        "groundLine": ground,
        "pixelsPerUnit": STYLE["pixelsPerUnit"],
        "durationsMs": times,
        "preview": "preview.gif",
        "atlas": "atlas.png",
        "frames": metadata,
        "quality": "quality.json",
        "sourceType": source_type,
        "originals": raw_paths,
        "atlasSha256": checksums["atlas.png"],
        "sha256": checksums,
    }
    manifest.update(
        {
            k: spec[k]
            for k in (
                "loopMode",
                "loopCount",
                "startPose",
                "endPose",
                "distancePerCycle",
                "allowedNext",
            )
        }
    )
    if repair:
        manifest["repair"] = repair
    save_json(stage / "manifest.json", manifest)
    return manifest


def validate_args(pet_id, version, direction):
    if not isinstance(pet_id, str) or not pet_id or len(pet_id) > 128:
        raise ValueError("Pet ID is required")
    if type(version) is not int or version < 1 or direction not in DIRECTIONS:
        raise ValueError("Invalid asset version or direction")


def process_animation(
    source: Path,
    output: Path,
    *,
    pet_id: str,
    action: str,
    species: str,
    direction="right",
    version=1,
    columns=None,
    rows=None,
    frame_count=None,
    reference: Path | None = None,
    pose_reference: Path | None = None,
):
    validate_args(pet_id, version, direction)
    spec = action_spec(species, action)
    columns = spec["columns"] if columns is None else columns
    rows = spec["rows"] if rows is None else rows
    count = spec["frameCount"] if frame_count is None else frame_count
    if (
        any(type(n) is not int or not 1 <= n <= 64 for n in (rows, columns, count))
        or columns * rows > 64
    ):
        raise ValueError("Invalid grid size")
    source = Path(source)
    raw, times, source_type = extract_frames(
        source, columns, rows, count, spec["durationMs"], frame_count
    )
    cleaned = remove_repeated_ground_lines(raw)
    frames, transforms = normalize(
        raw, action, pose_reference, spec.get("subjectScale", 1.0)
    )
    report = inspect_frames(raw, frames, spec, reference)
    report["removedGroundLines"] = cleaned
    if pose_reference:
        report["poseGuideSha256"] = digest(pose_reference)
    with publication(output) as stage:
        if source_type == "sequence":
            (stage / "raw-frames").mkdir()
            raw_paths = []
            for index, path in enumerate(numbered_frames(source)):
                filename = f"raw-frames/{index:03d}.png"
                shutil.copyfile(path, stage / filename)
                raw_paths.append(filename)
        else:
            raw_paths = [f"raw-original.{source_type}"]
            shutil.copyfile(source, stage / raw_paths[0])
        return write_bundle(
            stage,
            frames,
            times,
            spec,
            raw_paths=raw_paths,
            quality=report,
            transforms=transforms,
            columns=min(columns, len(frames)),
            pet_id=pet_id,
            action=action,
            species=species,
            version=version,
            direction=direction,
            source_type=source_type,
        )


def repair_animation(
    source: Path,
    replacement: Path,
    output: Path,
    *,
    index: int,
    pet_id: str,
    action: str,
    species: str,
    direction="right",
    version=1,
    reference=None,
    columns=None,
    rows=None,
    frame_count=None,
):
    """Patch one full cell; other normalized PNGs retain the previous pixels/timing."""
    validate_args(pet_id, version, direction)
    source = Path(source)
    # Raw source input is normalized once if there is no existing bundle.
    if not (source / "manifest.json").is_file():
        with TemporaryDirectory() as temp:
            bundle = Path(temp) / "base"
            process_animation(
                source,
                bundle,
                pet_id=pet_id,
                action=action,
                species=species,
                direction=direction,
                version=version,
                columns=columns,
                rows=rows,
                frame_count=frame_count,
                reference=reference,
            )
            return repair_animation(
                bundle,
                replacement,
                output,
                index=index,
                pet_id=pet_id,
                action=action,
                species=species,
                direction=direction,
                version=version,
                reference=reference,
            )
    manifest = json.loads((source / "manifest.json").read_text(encoding="utf-8"))
    if (
        manifest["petId"],
        manifest["species"],
        manifest["actionId"],
        manifest["direction"],
    ) != (pet_id, species, action, direction):
        raise ValueError("Repair source belongs to a different clip")
    if type(index) is not int or not 0 <= index < manifest["frameCount"] <= 64:
        raise ValueError("Invalid repair frame index")
    atlas_path = source / "atlas.png"
    if digest(atlas_path) != manifest["atlasSha256"]:
        raise ValueError("Source atlas checksum mismatch")
    frames = grid_cells(
        read_still(atlas_path),
        manifest["columns"],
        manifest["rows"],
        manifest["frameCount"],
    )
    new = extract_sprite(read_still(replacement))
    boxes_for([new])
    frames[index] = new.resize(frames[index].size, Image.Resampling.NEAREST)
    transforms = [
        {
            k: entry[k]
            for k in ("sourceBox", "x", "y", "width", "height", "groundOffsetPx")
        }
        for entry in manifest["frames"]
    ]
    box = boxes_for([frames[index]])[0]
    transforms[index] = {
        "sourceBox": list(boxes_for([new])[0]),
        "x": box[0],
        "y": box[1],
        "width": box[2] - box[0],
        "height": box[3] - box[1],
        "groundOffsetPx": STYLE["groundLine"] - box[3],
    }
    spec = action_spec(species, action)
    quality = inspect_frames(frames, frames, spec, reference)
    with publication(output) as stage:
        with Image.open(replacement) as img:
            ext = img.format.lower()
        filename = f"raw-repair.{ext}"
        shutil.copyfile(replacement, stage / filename)
        return write_bundle(
            stage,
            frames,
            manifest["durationsMs"],
            spec,
            raw_paths=[filename],
            quality=quality,
            transforms=transforms,
            columns=manifest["columns"],
            pet_id=pet_id,
            action=action,
            species=species,
            version=version,
            direction=direction,
            source_type="repair",
            repair={
                "frameIndex": index,
                "baseVersion": manifest["version"],
                "baseAtlasSha256": manifest["atlasSha256"],
            },
        )
