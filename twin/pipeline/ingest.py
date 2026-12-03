"""Bounded decoding and background extraction for generated artwork."""

import re
from collections import Counter
from pathlib import Path
from statistics import median

from PIL import Image, ImageChops, ImageDraw, ImageOps

MAX_FRAMES = 64
MAX_AREA = 16_777_216
MAX_TOTAL_AREA = 40_000_000
MAX_BYTES = 32 * 1024 * 1024


def check_image(path: Path, formats):
    path = Path(path)
    if path.stat().st_size > MAX_BYTES:
        raise ValueError("Generated image exceeds 32 MiB")
    image = Image.open(path)
    if image.format not in formats or image.width * image.height > MAX_AREA:
        image.close()
        raise ValueError("Unsupported image format or excessive image dimensions")
    return image


def extract_sprite(image):
    """Only erase a uniform background connected to the outside border."""
    rgba = image.convert("RGBA")
    alpha = rgba.getchannel("A")
    width, height = rgba.size
    corners = [(0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1)]
    if min(alpha.getpixel(xy) for xy in corners) < 64:
        rgba.putalpha(alpha.point(lambda a: 0 if a < 24 else a))
        return rgba
    colors = [rgba.getpixel(p)[:3] for p in corners]
    color = Counter(colors).most_common(1)[0][0]
    if sum(max(abs(a - b) for a, b in zip(c, color)) <= 12 for c in colors) < 3:
        raise ValueError("Expected a transparent or uniform removable background")
    rgb = rgba.convert("RGB")
    diff = ImageChops.difference(rgb, Image.new("RGB", rgba.size, color))
    red, green, blue = diff.split()
    maximum = ImageChops.lighter(red, ImageChops.lighter(green, blue))
    foreground = maximum.point(lambda distance: 255 if distance > 18 else 0)
    mask = ImageOps.expand(foreground, border=1, fill=0)
    ImageDraw.floodfill(mask, (0, 0), 128)
    outside = mask.crop((1, 1, width + 1, height + 1))
    rgba.putalpha(outside.point(lambda v: 0 if v == 128 else 255))
    return rgba


def read_still(path):
    with check_image(path, ("PNG", "JPEG", "WEBP")) as image:
        if getattr(image, "n_frames", 1) != 1:
            raise ValueError("Expected one still image")
        return ImageOps.exif_transpose(image).convert("RGBA")


def grid_cells(image, columns, rows, count):
    if not (1 <= count <= columns * rows <= MAX_FRAMES):
        raise ValueError("Invalid frame count or grid size")
    width, height = image.size
    if width // columns < 8 or height // rows < 8:
        raise ValueError("Grid cells are too small")
    cells = []
    for index in range(count):
        col, row = index % columns, index // columns
        rect = (
            round(col * width / columns),
            round(row * height / rows),
            round((col + 1) * width / columns),
            round((row + 1) * height / rows),
        )
        cells.append(image.crop(rect))
    return cells


def numbered_frames(path):
    items = list(Path(path).glob("*.png"))
    if not 1 <= len(items) <= MAX_FRAMES:
        raise ValueError("Expected 1–64 numbered PNG frames")
    numbers = [(re.search(r"(\d+)$", item.stem), item) for item in items]
    if any(match is None for match, _ in numbers):
        raise ValueError("Each frame filename must end with a unique sequence number")
    ordered = sorted((int(match[1]), item) for match, item in numbers)
    if len({index for index, _ in ordered}) != len(ordered):
        raise ValueError("Duplicate frame number")
    return [item for _, item in ordered]


def _ground_band(frame):
    """Detect a thin, ruler-straight strip below (or touching) the feet."""
    alpha = frame.getchannel("A")
    box = alpha.getbbox()
    if not box:
        return None
    x0, y0, x1, bottom = box
    width = x1 - x0
    max_height = max(2, round(frame.height * 0.035))
    if width < 24 or bottom - y0 <= max_height * 4:
        return None
    pattern = re.compile(b"[^\x00]+")
    mask = alpha.point(lambda value: 255 if value >= 32 else 0)
    runs = []
    for y in range(bottom - 1, max(y0, bottom - max_height - 2), -1):
        row = mask.crop((0, y, frame.width, y + 1)).tobytes()
        longest = max(
            pattern.finditer(row), key=lambda m: m.end() - m.start(), default=None
        )
        span = longest.end() - longest.start() if longest else 0
        if span >= width * 0.70:
            runs.append((y, longest.start(), longest.end()))
        elif runs:
            # The immediately adjacent animal should have distinct paw contacts.
            if span > width * 0.45:
                return None
            break
        elif bottom - y > 2:
            return None
    if not runs or bottom - runs[-1][0] > max_height or len(runs) < 2:
        return None
    if max(item[1] for item in runs) - min(item[1] for item in runs) > max(
        2, width * 0.03
    ):
        return None
    return (runs[-1][0], bottom)


def remove_repeated_ground_lines(frames):
    bands = [_ground_band(frame) for frame in frames]
    found = [(i, b) for i, b in enumerate(bands) if b]
    if len(found) < max(2, len(frames) * 0.75):
        return []
    # Sprite sheets often include a guide at exactly the same height in every
    # cell. An isolated straight contour in one resting pose stays untouched.
    heights = [band[0] / frames[i].height for i, band in found]
    middle = median(heights)
    changed = []
    for (i, (top, bottom)), height in zip(found, heights):
        if abs(height - middle) <= 0.025:
            frame = frames[i]
            # Keep the narrow outline directly beneath each planted paw. The
            # row just above a generated ruler may contain antialias fragments.
            top = max(2, top - 1)
            contact = frame.getchannel("A").crop((0, top - 1, frame.width, top))
            edge = frame.crop(
                (
                    0,
                    top,
                    frame.width,
                    min(bottom, top + max(1, round(frame.height * 0.007))),
                )
            )
            edge.putalpha(
                ImageChops.darker(
                    edge.getchannel("A"),
                    contact.resize(edge.size, Image.Resampling.NEAREST),
                )
            )
            frame.paste((0, 0, 0, 0), (0, top, frame.width, bottom))
            frame.paste(edge, (0, top))
            changed.append(i)
    return changed


def extract_frames(source, columns, rows, count, duration, requested_count=None):
    source = Path(source)
    if source.is_dir():
        paths = numbered_frames(source)
        frames = []
        total_area = 0
        total_bytes = 0
        for path in paths:
            total_bytes += path.stat().st_size
            with check_image(path, ("PNG",)) as image:
                total_area += image.width * image.height
                if (
                    total_area > MAX_TOTAL_AREA
                    or total_bytes > MAX_BYTES
                    or getattr(image, "n_frames", 1) != 1
                ):
                    raise ValueError("Frame sequence exceeds limits")
                frames.append(image.convert("RGBA"))
        if len({img.size for img in frames}) != 1:
            raise ValueError("Frame sequence must use one canvas size")
        times = [duration] * len(frames)
        original = "sequence"
    else:
        with check_image(source, ("PNG", "GIF", "WEBP")) as image:
            original = image.format.lower()
            if original == "gif":
                frames, times = [], []
                for index in range(MAX_FRAMES + 1):
                    try:
                        image.seek(index)
                    except EOFError:
                        break
                    if (
                        index == MAX_FRAMES
                        or (index + 1) * image.width * image.height > MAX_TOTAL_AREA
                    ):
                        raise ValueError("GIF exceeds decoded frame limit")
                    frames.append(image.convert("RGBA"))
                    delay = int(image.info.get("duration", duration)) or duration
                    times.append(max(10, min(60_000, delay)))
            else:
                if getattr(image, "n_frames", 1) != 1:
                    raise ValueError("Import animated assets as GIF or numbered PNGs")
                frames = grid_cells(image.convert("RGBA"), columns, rows, count)
                times = [duration] * len(frames)
    if requested_count is not None and len(frames) != requested_count:
        raise ValueError("Decoded frame count differs from requested frame count")
    return [extract_sprite(frame) for frame in frames], times, original
