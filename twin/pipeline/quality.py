"""Deterministic quality signals, recorded alongside each review candidate."""

from collections import Counter
from itertools import pairwise
from statistics import median

from PIL import Image, ImageChops, ImageStat

from twin.generation.catalog import STYLE

from .ingest import extract_sprite, grid_cells, read_still


def boxes_for(frames):
    boxes = [frame.getchannel("A").getbbox() for frame in frames]
    blank = [i for i, box in enumerate(boxes) if not box]
    if blank:
        raise ValueError(f"Empty frame(s): {blank}")
    return boxes


def normalize(frames, action, pose_reference=None, scale_hint=1.0):
    boxes = boxes_for(frames)
    frame_size = STYLE["frameSize"]
    ground = STYLE["groundLine"]
    bottom = max(box[3] for box in boxes)
    max_height = max((bottom if action == "jump" else box[3]) - box[1] for box in boxes)
    max_width = max(box[2] - box[0] for box in boxes)
    scale = scale_hint * min(
        STYLE["subjectMaxWidth"] / max_width, STYLE["subjectMaxHeight"] / max_height
    )
    if pose_reference is not None:
        guide = read_still(pose_reference)
        if guide.size != (frame_size, frame_size):
            raise ValueError("Pose guide must be a normalized single animation frame")
        left, top, right, foot = boxes_for([guide])[0]
        x0, y0, x1, y1 = boxes[0]
        # Estimate one uniform scale from the silhouettes of two matching poses.
        # Reserve a margin around the full clip, including any airborne motion.
        calibrated = (((right - left) / (x1 - x0)) * ((foot - top) / (y1 - y0))) ** 0.5
        scale = min(calibrated, (frame_size - 8) / max_width, (ground - 4) / max_height)
    normalized, shifts = [], []
    for frame, box in zip(frames, boxes):
        cut = frame.crop(box)
        width = max(1, round(cut.width * scale))
        height = max(1, round(cut.height * scale))
        elevation = round((bottom - box[3]) * scale) if action == "jump" else 0
        x = (frame_size - width) // 2
        y = ground - height - elevation
        canvas = Image.new("RGBA", (frame_size, frame_size))
        canvas.paste(cut.resize((width, height), Image.Resampling.NEAREST), (x, y))
        normalized.append(canvas)
        shifts.append(
            {
                "sourceBox": list(box),
                "x": x,
                "y": y,
                "width": width,
                "height": height,
                "groundOffsetPx": elevation,
            }
        )
    return normalized, shifts


def palette(frame):
    thumb = frame.resize((48, 48), Image.Resampling.NEAREST)
    colors = Counter()
    for count, (r, g, b, a) in thumb.getcolors(48 * 48):
        if a >= 128:
            colors[(r // 48, g // 48, b // 48)] += count
    total = sum(colors.values()) or 1
    return {key: n / total for key, n in colors.items()}


def palette_distance(a, b):
    return 1 - sum(min(a[k], b.get(k, 0)) for k in a)


def difference(a, b):
    # Composite before differencing so colors in fully transparent pixels have no influence.
    bg = Image.new("RGBA", a.size, (92, 88, 98, 255))
    a = Image.alpha_composite(bg, a).convert("RGB")
    b = Image.alpha_composite(bg, b).convert("RGB")
    return sum(ImageStat.Stat(ImageChops.difference(a, b)).mean) / (3 * 255)


def inspect_frames(raw, normalized, spec, reference=None):
    warnings = []
    boxes = boxes_for(raw)
    clipped = [
        i
        for i, (box, frame) in enumerate(zip(boxes, raw))
        if box[0] <= 0 or box[1] <= 0 or box[2] >= frame.width or box[3] >= frame.height
    ]
    if clipped:
        warnings.append(f"主体接触画格边缘，请检查裁切：{clipped}")
    duplicates = [
        i
        for i in range(1, len(normalized))
        if normalized[i].tobytes() == normalized[i - 1].tobytes()
    ]
    if duplicates:
        warnings.append(f"相邻帧完全相同：{duplicates}")
    changes = [difference(a, b) for a, b in pairwise(normalized)]
    seam = difference(normalized[-1], normalized[0])
    if (
        spec["loopMode"] in ("loop", "finite")
        and changes
        and seam > max(0.08, median(changes) * 2.5)
    ):
        warnings.append("循环接缝的画面变化高于相邻帧。")
    palette_ref = (
        palette(normalized[0])
        if reference is None
        else palette(extract_sprite(read_still(reference)))
    )
    distances = [
        round(palette_distance(palette(f), palette_ref), 4) for f in normalized
    ]
    if max(distances) > 0.44:
        warnings.append("部分帧与参考色板差异较大，请检查身份特征。")
    jitter = [
        i + 1
        for i in range(len(boxes) - 1)
        if abs(
            (boxes[i][0] + boxes[i][2]) / 2 - (boxes[i + 1][0] + boxes[i + 1][2]) / 2
        )
        > raw[i].width * 0.16
    ]
    if jitter:
        warnings.append(f"原始画格主体横向位置变化较大：{jitter}")
    return {
        "status": "warning" if warnings else "pass",
        "errors": [],
        "warnings": warnings,
        "clippedFrames": clipped,
        "duplicateFrames": duplicates,
        "positionJumps": jitter,
        "seamDifference": round(seam, 4),
        "adjacentDifferences": [round(v, 4) for v in changes],
        "paletteDistances": distances,
        "paletteReference": "master" if reference else "first-frame",
        "identityReview": "Compare asymmetric markings, silhouette and accessories with the confirmed master.",
    }


def validate_reference(source, *, multi=False):
    image = read_still(source)
    cells = grid_cells(image, 2, 2, 4) if multi else [image]
    frames = [extract_sprite(cell) for cell in cells]
    boxes = boxes_for(frames)
    cropped = [
        i
        for i, (box, frame) in enumerate(zip(boxes, frames))
        if 0 in box[:2] or box[2] == frame.width or box[3] == frame.height
    ]
    warnings = [f"主体接触边缘：{cropped}"] if cropped else []
    colors = Counter()
    for frame, box in zip(frames, boxes):
        thumb = frame.crop(box).resize((48, 48), Image.Resampling.NEAREST)
        for count, (red, green, blue, alpha) in thumb.getcolors(48 * 48):
            if alpha >= 128:
                colors[(red // 16 * 16, green // 16 * 16, blue // 16 * 16)] += count
    return {
        "status": "warning" if warnings else "pass",
        "warnings": warnings,
        "errors": [],
        "width": image.width,
        "height": image.height,
        "subjectBoxes": boxes,
        "palette": [
            f"#{r:02x}{g:02x}{b:02x}" for (r, g, b), _ in colors.most_common(16)
        ],
        "aspectRatios": [round((b[2] - b[0]) / (b[3] - b[1]), 4) for b in boxes],
    }


def split_reference_views(source, output):
    from pathlib import Path

    output = Path(output)
    output.mkdir(parents=True, exist_ok=True)
    cells = [extract_sprite(cell) for cell in grid_cells(read_still(source), 2, 2, 4)]
    boxes_for(cells)
    paths = {}
    for direction, frame in zip(STYLE["directionalViews"], cells):
        dest = output / f"{direction}.png"
        frame.save(dest)
        paths[direction] = dest
    return paths
