import errno
import hashlib
import io
import json
from contextlib import ExitStack
from typing import Any, Literal, NamedTuple

from fastapi import APIRouter, File, Form, HTTPException, UploadFile
from fastapi.responses import FileResponse, Response
from PIL import Image, ImageFilter, ImageOps, ImageStat, UnidentifiedImageError
from pydantic import Field

from .accounts import Input, User, limit
from . import cleanup
from .sample_names import sample_label
from .store import (
    audit,
    base,
    connection,
    digest,
    dump,
    now,
    pet_for,
    photo_signature,
    require,
    uid,
    write_profile,
)

router = APIRouter(prefix="/api")
MAX_PHOTO = 12 * 1024 * 1024
MAX_PIXELS = 16_000_000


class PetName(Input):
    name: str = Field(min_length=1, max_length=80, pattern=r"\S")


class NewPet(PetName):
    species: Literal["cat", "dog"]


class Corrections(Input):
    features: dict[str, Any]


def bounded_json(value):
    try:
        data = dump(value)
    except (ValueError, TypeError, RecursionError) as error:
        raise HTTPException(422, "Invalid JSON content") from error
    if not value or len(data.encode()) > 64 * 1024:
        raise HTTPException(422, "Features must be nonempty and fit in 64 KiB")


def bounded_upload(file, limit):
    data = file.read(limit + 1)
    if not data or len(data) > limit:
        raise HTTPException(413, "File is empty or exceeds the upload limit")
    return data


def inspect_photo(data):
    try:
        with Image.open(io.BytesIO(data)) as img:
            if (
                img.format not in ("PNG", "JPEG", "WEBP")
                or getattr(img, "n_frames", 1) != 1
            ):
                raise HTTPException(
                    415, "Upload one JPEG, PNG or WebP photograph per file"
                )
            width, height = img.size
            if width * height > MAX_PIXELS or min(width, height) < 32:
                raise HTTPException(
                    422,
                    "Photo dimensions must be at least 32 px and at most 16 megapixels",
                )
            mime = Image.MIME[img.format]
            img.verify()
        with Image.open(io.BytesIO(data)) as img:
            img = ImageOps.exif_transpose(img).convert("L")
            img.thumbnail((512, 512))
            luminance = ImageStat.Stat(img).mean[0]
            edge = ImageStat.Stat(img.filter(ImageFilter.FIND_EDGES)).stddev[0]
    except (
        OSError,
        ValueError,
        Image.DecompressionBombError,
        UnidentifiedImageError,
    ) as e:
        raise HTTPException(422, "Could not decode a complete photograph") from e
    warnings = []
    if min(width, height) < 256:
        warnings.append("Low resolution")
    if luminance < 45 or luminance > 215:
        warnings.append("Difficult lighting")
    if edge < 12:
        warnings.append("Low detail or possible blur")
    return mime, {
        "width": width,
        "height": height,
        "luminance": round(luminance, 1),
        "edge_contrast": round(edge, 1),
        "warnings": warnings,
    }


PET_VIEW = """
    SELECT p.*, CASE
        WHEN EXISTS (SELECT 1 FROM assets a INDEXED BY ready_standing_pets WHERE a.pet_id=p.id AND a.active=1
            AND a.status='approved' AND a.kind='animation' AND a.start_pose='standing') THEN 'ready'
        WHEN EXISTS (SELECT 1 FROM photos ph WHERE ph.pet_id=p.id) THEN 'needs_standing_clip'
        ELSE 'needs_photo' END AS habitat_status
    FROM pets p
"""


def public_pet(db, user, pet_id):
    row = require(db.execute(
        PET_VIEW + " WHERE p.user_id=? AND p.id=?", (user, pet_id)
    ).fetchone())
    return {**dict(row), **sample_label(db, row)}


def insert_pet(db, user, name, species):
    key = uid()
    db.execute("INSERT INTO pets VALUES(?,?,?,?,?,?)", (key, user, name.strip(), species, now(), now()))
    db.execute("INSERT INTO profiles(pet_id,updated_at) VALUES(?,?)", (key, now()))
    audit(db, user, "pet.create", key)
    return key


@router.get("/pets")
def pets(user: User):
    with connection() as db:
        rows = db.execute(PET_VIEW + " WHERE p.user_id=? ORDER BY p.created_at,p.id", (user,))
        return [{**dict(row), **sample_label(db, row)} for row in rows]


@router.post("/pets", status_code=201)
def create_pet(data: NewPet, user: User):
    with connection(True) as db:
        return public_pet(db, user, insert_pet(db, user, data.name, data.species))


@router.post("/pets/with-photo", status_code=201)
def create_with_photo(
    user: User,
    name: str = Form(..., min_length=1, max_length=80, pattern=r"\S"),
    species: Literal["cat", "dog"] = Form(...),
    request_id: str = Form(..., min_length=32, max_length=32, pattern=r"^[0-9a-fA-F]{32}$"),
    file: UploadFile = File(...),
):
    photo = read_photo(user, file)
    fingerprint = digest([name.strip(), species, photo.sha])
    with ExitStack() as rollback_files:
        with connection(True) as db:
            previous = db.execute(
                "SELECT pet_id,fingerprint FROM pet_photo_creations WHERE user_id=? AND request_id=?",
                (user, request_id.lower()),
            ).fetchone()
            if previous:
                if previous["fingerprint"] != fingerprint:
                    raise HTTPException(409, "Request ID already used for different pet details")
                return public_pet(db, user, previous["pet_id"])
            key = insert_pet(db, user, name, species)
            insert_photo(db, user, key, photo, rollback_files)
            db.execute("INSERT INTO pet_photo_creations VALUES(?,?,?,?)", (user, request_id.lower(), fingerprint, key))
            result = public_pet(db, user, key)
        rollback_files.pop_all()
    return result


@router.get("/pets/{pet_id}")
def get_pet(pet_id: str, user: User):
    with connection() as db:
        return public_pet(db, user, pet_id)


@router.patch("/pets/{pet_id}")
def edit_pet(pet_id: str, data: PetName, user: User):
    with connection(True) as db:
        pet_for(db, user, pet_id)
        db.execute(
            "UPDATE pets SET name=?,updated_at=? WHERE id=?",
            (data.name.strip(), now(), pet_id),
        )
        return public_pet(db, user, pet_id)


@router.delete("/pets/{pet_id}")
def delete_pet(pet_id: str, user: User):
    with connection(True) as db:
        pet_for(db, user, pet_id)
        cleanup.enqueue(db, pet_id)
        db.execute("DELETE FROM pets WHERE id=?", (pet_id,))
        audit(db, user, "pet.delete", pet_id)
    cleanup.remove_files(pet_id)
    return {"ok": True}


def public_photo(row):
    return {
        **dict(row),
        "quality": json.loads(row["quality"]),
        "url": f"/api/pets/{row['pet_id']}/photos/{row['id']}/file",
    }


@router.get("/pets/{pet_id}/photos")
def photos(pet_id: str, user: User):
    with connection() as db:
        pet_for(db, user, pet_id)
        return [
            public_photo(r)
            for r in db.execute(
                "SELECT * FROM photos WHERE pet_id=? ORDER BY created_at,rowid", (pet_id,)
            )
        ]


@router.get("/pets/{pet_id}/portrait")
def portrait(pet_id: str, user: User):
    with connection() as db:
        pet_for(db, user, pet_id)
        first = require(db.execute(
            "SELECT id FROM photos WHERE pet_id=? ORDER BY created_at,rowid LIMIT 1",
            (pet_id,),
        ).fetchone())
    try:
        with Image.open(base() / "photos" / pet_id / first["id"]) as original:
            original.draft("RGB", (384, 384))
            oriented = ImageOps.exif_transpose(original)
            tile = ImageOps.fit(oriented.convert("RGB"), (192, 192), Image.Resampling.LANCZOS)
            encoded = io.BytesIO()
            tile.save(encoded, "JPEG", quality=86)
    except FileNotFoundError as error:
        raise HTTPException(404, "Photo not found") from error
    return Response(encoded.getvalue(), media_type="image/jpeg", headers={"Cache-Control": "private, no-store"})


class PhotoData(NamedTuple):
    data: bytes
    sha: str
    mime: str
    quality: dict


def read_photo(user, file):
    limit("photos:" + user, 100, 3600)
    data = bounded_upload(file.file, MAX_PHOTO)
    mime, quality = inspect_photo(data)
    return PhotoData(data, hashlib.sha256(data).hexdigest(), mime, quality)


def remove_empty_photo_dir(folder):
    try:
        folder.rmdir()
    except FileNotFoundError:
        pass
    except OSError as error:
        # A concurrent upload may have committed just after this transaction rolled back.
        if error.errno not in (errno.ENOTEMPTY, errno.EEXIST):
            raise


def insert_photo(db, user, pet_id, photo, rollback_files):
    previous = db.execute("SELECT * FROM photos WHERE pet_id=? AND sha256=?", (pet_id, photo.sha)).fetchone()
    if previous:
        return public_photo(previous)
    if db.execute("SELECT count(*) FROM photos WHERE pet_id=?", (pet_id,)).fetchone()[0] >= 12:
        raise HTTPException(409, "A pet can have up to 12 photographs")
    key = uid()
    dest = base() / "photos" / pet_id / key
    if not dest.parent.exists():
        dest.parent.mkdir()
        rollback_files.callback(remove_empty_photo_dir, dest.parent)
    with dest.open("xb") as output:
        rollback_files.callback(dest.unlink, missing_ok=True)
        output.write(photo.data)
    db.execute("INSERT INTO photos VALUES(?,?,?,?,?,?,?)",
               (key, pet_id, photo.mime, photo.sha, len(photo.data), dump(photo.quality), now()))
    audit(db, user, "photo.upload", key)
    return public_photo(db.execute("SELECT * FROM photos WHERE id=?", (key,)).fetchone())


@router.post("/pets/{pet_id}/photos", status_code=201)
def upload_photo(pet_id: str, user: User, file: UploadFile = File(...)):
    with connection() as db:
        pet_for(db, user, pet_id)
    photo = read_photo(user, file)
    with ExitStack() as rollback_files:
        with connection(True) as db:
            pet_for(db, user, pet_id)
            result = insert_photo(db, user, pet_id, photo, rollback_files)
        rollback_files.pop_all()
    return result


@router.get("/pets/{pet_id}/photos/{photo_id}/file")
def photo_file(pet_id: str, photo_id: str, user: User):
    with connection() as db:
        pet_for(db, user, pet_id)
        row = require(
            db.execute(
                "SELECT * FROM photos WHERE pet_id=? AND id=?", (pet_id, photo_id)
            ).fetchone()
        )
        return FileResponse(
            base() / "photos" / pet_id / photo_id, media_type=row["mime"]
        )


@router.delete("/pets/{pet_id}/photos/{photo_id}")
def delete_photo(pet_id: str, photo_id: str, user: User):
    with connection(True) as db:
        pet_for(db, user, pet_id)
        if not db.execute(
            "DELETE FROM photos WHERE id=? AND pet_id=?", (photo_id, pet_id)
        ).rowcount:
            raise HTTPException(404, "Photo not found")
        cleanup.enqueue(db, pet_id, photo_id)
        audit(db, user, "photo.delete", photo_id)
    cleanup.remove_files(pet_id, photo_id)
    return {"ok": True}


def profile_view(db, pet_id):
    row = db.execute("SELECT * FROM profiles WHERE pet_id=?", (pet_id,)).fetchone()
    pet = db.execute("SELECT * FROM pets WHERE id=?", (pet_id,)).fetchone()
    master = db.execute(
        "SELECT id,version,quality,provenance FROM assets WHERE pet_id=? AND active=1 AND kind='master'",
        (pet_id,),
    ).fetchone()
    views = db.execute(
        "SELECT id FROM assets WHERE pet_id=? AND active=1 AND kind='views'", (pet_id,)
    ).fetchone()
    analysis = db.execute(
        "SELECT j.result FROM profile_versions v JOIN jobs j ON v.source='analysis:'||j.id "
        "WHERE v.pet_id=? ORDER BY v.version DESC LIMIT 1",
        (pet_id,),
    ).fetchone()
    evidence = json.loads(analysis[0]) if analysis else {}
    quality = json.loads(master["quality"]) if master else {}
    return {
        **dict(row),
        "features": json.loads(row["features"]),
        "current": row["photo_signature"] == photo_signature(db, pet_id),
        "user_id": pet["user_id"],
        "name": pet["name"],
        "species": pet["species"],
        "created_at": pet["created_at"],
        "photo_ids": [
            r[0]
            for r in db.execute(
                "SELECT id FROM photos WHERE pet_id=? ORDER BY id", (pet_id,)
            )
        ],
        "unknown": evidence.get("unknown", []),
        "warnings": evidence.get("warnings", []),
        "photo_assessments": evidence.get("photos", []),
        "palette": quality.get("palette", []),
        "aspect_ratios": quality.get("aspectRatios", []),
        "master_asset_id": master["id"] if master else None,
        "master_version": master["version"] if master else None,
        "master_generation": json.loads(master["provenance"]) if master else None,
        "views_asset_id": views[0] if views else None,
    }


@router.get("/pets/{pet_id}/profile")
def profile(pet_id: str, user: User):
    with connection() as db:
        pet_for(db, user, pet_id)
        return profile_view(db, pet_id)


@router.patch("/pets/{pet_id}/profile")
def edit_profile(pet_id: str, data: Corrections, user: User):
    bounded_json(data.features)
    with connection(True) as db:
        pet = pet_for(db, user, pet_id)
        current = profile_view(db, pet_id)
        if not current["current"]:
            raise HTTPException(
                409, "Approve an analysis of the current photographs first"
            )
        # Corrections are scoped to traits recognized by the approved analysis.
        if set(data.features) - set(current["features"]):
            raise HTTPException(
                422, "Only fields in the approved analysis may be corrected"
            )
        features = {**current["features"], **data.features}
        if "species" in features and features["species"] != pet["species"]:
            raise HTTPException(422, "Species must match the pet")
        write_profile(
            db, pet_id, features, "user-correction", current["photo_signature"]
        )
        audit(db, user, "profile.correct", pet_id)
        return profile_view(db, pet_id)
