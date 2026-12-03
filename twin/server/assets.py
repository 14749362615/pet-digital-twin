import json
import mimetypes
import os
import tempfile
import zipfile
from pathlib import Path

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse
from starlette.background import BackgroundTask

from .accounts import User
from .sample_names import sample_label
from .store import asset_for, audit, base, connection, pet_for

router = APIRouter(prefix="/api")


def asset_url(asset_id, name):
    return f"/api/assets/{asset_id}/files/{name}"


def public_asset(row):
    files = [
        {**f, "url": asset_url(row["id"], f["name"])} for f in json.loads(row["files"])
    ]
    return {
        **dict(row),
        "files": files,
        "active": bool(row["active"]),
        "quality": json.loads(row["quality"]),
        "provenance": json.loads(row["provenance"]),
    }


def activate(db, asset):
    # A new identity base invalidates dependent releases in a single transaction.
    pet = asset["pet_id"]
    if asset["active"]:
        return
    if asset["kind"] == "master":
        db.execute("UPDATE assets SET active=0 WHERE pet_id=?", (pet,))
    elif asset["kind"] == "views":
        db.execute(
            "UPDATE assets SET active=0 WHERE pet_id=? AND kind IN ('views','animation')",
            (pet,),
        )
    else:
        db.execute(
            "UPDATE assets SET active=0 WHERE pet_id=? AND kind=? AND action=? AND direction=?",
            (pet, asset["kind"], asset["action"], asset["direction"]),
        )
    db.execute(
        "UPDATE assets SET active=1,status='approved' WHERE id=?", (asset["id"],)
    )


@router.get("/pets/{pet_id}/assets")
def assets(pet_id: str, user: User):
    with connection() as db:
        pet_for(db, user, pet_id)
        return [
            public_asset(r)
            for r in db.execute(
                "SELECT * FROM assets WHERE pet_id=? ORDER BY created_at DESC,version DESC",
                (pet_id,),
            )
        ]


@router.get("/assets/{asset_id}/files/{name:path}")
def file(asset_id: str, name: str, user: User):
    with connection() as db:
        asset = asset_for(db, user, asset_id)
        if name not in {f["name"] for f in json.loads(asset["files"])}:
            raise HTTPException(404, "File not found")
        path = base() / "assets" / asset["pet_id"] / asset_id / name
        return FileResponse(
            path, media_type=mimetypes.guess_type(name)[0] or "application/octet-stream"
        )


@router.post("/assets/{asset_id}/activate")
def rollback(asset_id: str, user: User):
    with connection(True) as db:
        asset = asset_for(db, user, asset_id)
        if asset["status"] != "approved":
            raise HTTPException(409, "Approve this asset first")
        snap = json.loads(
            db.execute(
                "SELECT snapshot FROM jobs WHERE id=?", (asset["job_id"],)
            ).fetchone()[0]
        )
        for kind in ("master", "views"):
            if snap.get(kind):
                if not db.execute(
                    "SELECT 1 FROM assets WHERE id=? AND active=1", (snap[kind],)
                ).fetchone():
                    raise HTTPException(409, "Activate the matching parent asset first")
        activate(db, asset)
        audit(db, user, "asset.activate", asset_id)
        return public_asset(asset_for(db, user, asset_id))


@router.get("/assets/{asset_id}/export")
def export(asset_id: str, user: User):
    with connection() as db:
        asset = asset_for(db, user, asset_id)
    fd, file_name = tempfile.mkstemp(suffix=".zip", dir=base() / "scratch")
    os.close(fd)
    destination = Path(file_name)
    folder = base() / "assets" / asset["pet_id"] / asset_id
    try:
        with zipfile.ZipFile(
            destination, "w", compression=zipfile.ZIP_STORED
        ) as archive:
            for record in json.loads(asset["files"]):
                archive.write(folder / record["name"], record["name"])
    except BaseException:
        destination.unlink(missing_ok=True)
        raise
    return FileResponse(
        destination,
        filename=f"{asset['kind']}-{asset['version']}.zip",
        background=BackgroundTask(destination.unlink, missing_ok=True),
    )


@router.get("/pets/{pet_id}/manifest")
def manifest(pet_id: str, user: User):
    with connection() as db:
        pet = pet_for(db, user, pet_id)
        rows = db.execute(
            "SELECT * FROM assets WHERE pet_id=? AND active=1 AND status='approved' AND kind='animation' "
            "ORDER BY action,direction",
            (pet_id,),
        )
        animations = []
        for row in rows:
            files = {f["name"]: f["sha256"] for f in json.loads(row["files"])}
            animations.append(
                {
                    "action": row["action"],
                    "direction": row["direction"],
                    "version": row["version"],
                    "asset_id": row["id"],
                    "metadata_url": asset_url(row["id"], "manifest.json"),
                    "sheet_url": asset_url(row["id"], "atlas.png"),
                    "sheet_sha256": files["atlas.png"],
                }
            )
        return {
            "pet_id": pet_id,
            "name": pet["name"],
            **sample_label(db, pet),
            "species": pet["species"],
            "animations": animations,
        }
