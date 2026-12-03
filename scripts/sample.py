"""Import the photographed and reviewed public examples into a chosen account."""

import argparse
import getpass
import hashlib
import json
import os
import time
from io import BytesIO
from pathlib import Path
from urllib.parse import urlsplit

import httpx
from PIL import Image

SAMPLES = Path(__file__).resolve().parents[1] / "resources" / "samples"
NAMES = {
    key: (sample["name"], sample["species"], sample["photo"])
    for key, sample in json.loads((SAMPLES / "catalog.json").read_text(encoding="utf-8")).items()
}


def decoded_atlas_hash(data, manifest):
    """Check transport integrity before comparing platform-independent RGBA pixels."""
    sha = hashlib.sha256(data).hexdigest()
    if sha != manifest["atlasSha256"] or sha != manifest["sha256"]["atlas.png"]:
        raise ValueError("Atlas file checksum does not match its own manifest")
    size = (
        manifest["frameWidth"] * manifest["columns"],
        manifest["frameHeight"] * manifest["rows"],
    )
    with Image.open(BytesIO(data)) as atlas:
        if (
            atlas.format != "PNG"
            or atlas.size != size
            or getattr(atlas, "n_frames", 1) != 1
        ):
            raise ValueError(
                "Atlas dimensions or file format do not match the reviewed grid"
            )
        return hashlib.sha256(atlas.convert("RGBA").tobytes()).hexdigest()


def verify_reviewed_clip(reviewed_bundle, candidate_manifest, candidate_png, pet_id):
    reviewed = json.loads((reviewed_bundle / "manifest.json").read_bytes())
    if candidate_manifest["petId"] != pet_id:
        raise ValueError("Candidate belongs to a different pet")
    # A review applies to all pose, timing, frame layout and displacement fields.
    # Container-local identity, version numbering and encoded-file digests vary.
    assigned = {"petId", "version", "atlasSha256", "sha256"}
    expected = {k: v for k, v in reviewed.items() if k not in assigned}
    actual = {k: v for k, v in candidate_manifest.items() if k not in assigned}
    if actual != expected:
        changed = sorted(
            k
            for k in actual.keys() | expected.keys()
            if actual.get(k) != expected.get(k)
        )
        raise ValueError(
            f"Animation metadata differs from the reviewed clip: {changed}"
        )
    for name in reviewed["originals"]:
        if reviewed["sha256"][name] != candidate_manifest["sha256"].get(name):
            raise ValueError("Source artwork differs from the reviewed original")
    local_hash = decoded_atlas_hash(
        (reviewed_bundle / "atlas.png").read_bytes(), reviewed
    )
    if decoded_atlas_hash(candidate_png, candidate_manifest) != local_hash:
        raise ValueError("Decoded RGBA pixels differ from the reviewed atlas")


class Studio:
    def __init__(self, client):
        self.client = client

    def api(self, method, route, **kwargs):
        response = self.client.request(method, route, **kwargs)
        if response.is_error:
            try:
                message = response.json().get("detail", response.reason_phrase)
            except ValueError:
                message = response.reason_phrase
            raise RuntimeError(f"{method} {route} [{response.status_code}] {message}")
        return response.json()

    def pet(self, name, species, photo):
        photo_hash = hashlib.sha256(photo.read_bytes()).hexdigest()
        for pet in self.api("GET", "pets"):
            if pet["name"] == name and pet["species"] == species:
                photos = self.api("GET", f"pets/{pet['id']}/photos")
                if len(photos) == 1 and photos[0]["sha256"] == photo_hash:
                    return pet["id"]
        pet = self.api("POST", "pets", json={"name": name, "species": species})
        with photo.open("rb") as file:
            self.api(
                "POST", f"pets/{pet['id']}/photos", files={"file": (photo.name, file)}
            )
        return pet["id"]

    def import_reviewed(
        self, pet, kind, path, reviewed_bundle=None, declared=None, **params
    ):
        if declared:
            params["provenance"] = json.dumps(declared, ensure_ascii=False)
        with path.open("rb") as file:
            job = self.api(
                "POST",
                f"pets/{pet}/imports",
                data={"kind": kind, **params},
                files={"file": (path.name, file)},
            )
        deadline = time.monotonic() + 180
        while job["status"] not in (
            "Completed",
            "Failed",
            "Cancelled",
            "AwaitingReview",
        ):
            if time.monotonic() > deadline:
                raise RuntimeError(
                    f"Timed out waiting for job {job['id']}. Check worker status."
                )
            time.sleep(0.4)
            job = self.api("GET", f"jobs/{job['id']}")
        if reviewed_bundle and job["status"] in ("AwaitingReview", "Completed"):
            asset = job["result"]["asset_id"]
            atlas = self.client.get(f"assets/{asset}/files/atlas.png")
            atlas.raise_for_status()
            metadata = self.api("GET", f"assets/{asset}/files/manifest.json")
            try:
                verify_reviewed_clip(reviewed_bundle, metadata, atlas.content, pet)
            except (ValueError, KeyError, OSError) as exc:
                if job["status"] == "AwaitingReview":
                    self.api("POST", f"jobs/{job['id']}/reject")
                raise RuntimeError(f"{path.name}: {exc}") from exc
        if job["status"] == "AwaitingReview":
            job = self.api("POST", f"jobs/{job['id']}/approve")
        if job["status"] != "Completed":
            raise RuntimeError(f"{kind} job ended in {job['status']}: {job['error']}")
        return job


def seed(studio, sample, qa):
    release = qa["pets"][sample]
    if not release.get("accepted"):
        raise ValueError(f"No reviewed actions available for {sample}")
    root = SAMPLES / sample
    trace_file = root / "provenance.json"
    trace = (
        json.loads(trace_file.read_text("utf-8-sig")) if trace_file.is_file() else {}
    )
    name, species, filename = NAMES[sample]
    entries = []
    for stem in release["accepted"]:
        action, direction = stem.rsplit("-", 1)
        if not action.replace("_", "").isalnum() or direction not in (
            "right",
            "left",
            "front",
            "back",
        ):
            raise ValueError("Invalid release entry")
        layout = release.get("layouts", {}).get(stem, {})
        entries.append(
            (
                root / "sources" / (stem + ".png"),
                {
                    "action": action,
                    "direction": direction,
                    "reviewed_bundle": root / "motions" / stem,
                    **layout,
                },
            )
        )
    inputs = [
        root / filename,
        root / "analysis.json",
        root / "master.png",
        root / "views.png",
        *(p for p, _ in entries),
    ]
    for path in inputs:
        if not path.is_file():
            raise ValueError("Missing reviewed sample input: " + path.name)
    pet_id = studio.pet(name, species, root / filename)
    for kind, source, params in [
        ("analysis", root / "analysis.json", {}),
        ("master", root / "master.png", {}),
        ("views", root / "views.png", {}),
        *(("animation", path, params) for path, params in entries),
    ]:
        declared = (
            trace.get("motions", {}).get(source.stem)
            if kind == "animation"
            else trace.get(kind)
        )
        job = studio.import_reviewed(pet_id, kind, source, declared=declared, **params)
        print(f"{name} {source.name} {job['status']}", flush=True)
    manifest = studio.api("GET", f"pets/{pet_id}/manifest")
    clips = {(c["action"], c["direction"]) for c in manifest["animations"]}
    if any((p["action"], p["direction"]) not in clips for _, p in entries):
        raise RuntimeError("Reviewed animations missing from Unity manifest")
    return pet_id


def place_samples(studio, pet_ids):
    for _ in range(3):
        read = studio.client.get("world")
        read.raise_for_status()
        world = read.json()
        placements = world["pets"]
        missing = [
            pet for pet in pet_ids if not any(p["pet_id"] == pet for p in placements)
        ]
        if not missing:
            return
        for pet in missing:
            locations = [
                (x, y) for y in (0, -1.5, 1.5, -3) for x in (-1, 1, -2.5, 2.5, -4, 4)
            ]
            position = next(
                (
                    (x, y)
                    for x, y in locations
                    if all(
                        (p["x"] - x) ** 2 + (p["y"] - y) ** 2 >= 1 for p in placements
                    )
                ),
                None,
            )
            if position is None:
                raise RuntimeError(
                    "No free central sample placement. Select a location in the world."
                )
            placements.append(
                {
                    "pet_id": pet,
                    "x": position[0],
                    "y": position[1],
                    "direction": "right",
                }
            )
        update = studio.client.put(
            "world",
            json={"scene": world["scene"], "pets": placements},
            headers={"If-Match": read.headers.get("etag", "")},
        )
        if update.status_code == 412:
            continue
        update.raise_for_status()
        return
    raise RuntimeError("World changed concurrently. Retry sample placement.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--origin", default=os.getenv("TWIN_ORIGIN", "http://127.0.0.1:8000")
    )
    parser.add_argument(
        "--sample",
        action="append",
        choices=NAMES,
        help="Repeat to select multiple samples",
    )
    args = parser.parse_args()
    origin = urlsplit(args.origin)
    if (
        origin.username
        or origin.password
        or origin.query
        or origin.fragment
        or origin.path not in ("", "/")
    ):
        parser.error("Supply a server origin without credentials or path")
    if origin.scheme != "https" and not (
        origin.scheme == "http" and origin.hostname in ("127.0.0.1", "localhost", "::1")
    ):
        parser.error("Use HTTPS or a loopback HTTP origin")
    email = os.environ.get("TWIN_SAMPLE_EMAIL") or input("Existing account email: ")
    password = os.environ.get("TWIN_SAMPLE_PASSWORD") or getpass.getpass("Password: ")
    qa = json.loads((SAMPLES / "qa.json").read_text("utf-8-sig"))
    if qa["schemaVersion"] != 1:
        raise ValueError("Unsupported sample release format")
    with httpx.Client(base_url=args.origin.rstrip("/") + "/api/", timeout=60) as client:
        studio = Studio(client)
        studio.api("POST", "auth/login", json={"email": email, "password": password})
        try:
            selected = args.sample or list(NAMES)
            pet_ids = [seed(studio, sample, qa) for sample in selected]
            place_samples(studio, pet_ids)
        finally:
            studio.api("POST", "auth/logout")


if __name__ == "__main__":
    main()
