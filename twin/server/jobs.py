import hashlib
import json
import os
from typing import Literal

from fastapi import APIRouter, File, Form, HTTPException, UploadFile
from pydantic import Field

from .accounts import Input, User
from .assets import activate
from .pets import bounded_json, bounded_upload
from .store import (
    audit,
    base,
    connection,
    digest,
    dump,
    job_for,
    now,
    pet_for,
    photo_signature,
    uid,
    write_profile,
)
from .world import Direction

router = APIRouter(prefix="/api")
Kind = Literal["analysis", "master", "views", "animation"]
RUNNING = ("Analyzing", "Generating", "Processing", "Validating")


class RequestJob(Input):
    pet_id: str
    kind: Kind
    action: str = Field(default="idle", max_length=48)
    direction: Direction = "right"
    idempotency_key: str | None = Field(default=None, min_length=1, max_length=120)
    priority: int = Field(default=0, ge=0, le=5)
    force: bool = False
    repair_index: int | None = Field(default=None, ge=0, lt=64)
    issue: str | None = Field(default=None, max_length=500)


def public_job(row):
    keys = (
        "id",
        "pet_id",
        "kind",
        "action",
        "direction",
        "status",
        "priority",
        "source",
        "error",
        "attempt",
        "created_at",
        "updated_at",
    )
    return {
        **{k: row[k] for k in keys},
        "result": json.loads(row["result"]) if row["result"] else None,
    }


def snapshot(db, pet, kind):
    from twin.generation import STYLE
    from twin.generation.catalog import ACTION_RELEASE, PromptBook

    pet_id = pet["id"]
    photos = [
        r[0]
        for r in db.execute(
            "SELECT id FROM photos WHERE pet_id=? ORDER BY id", (pet_id,)
        )
    ]
    if not photos:
        raise HTTPException(409, "Upload a real pet photograph first")
    prompts = PromptBook()
    snap = {
        "photos": photos,
        "species": pet["species"],
        "style": STYLE["version"],
        "photo_signature": photo_signature(db, pet_id),
        "promptVersion": prompts.version,
        "promptLanguage": prompts.language,
        "actionVersion": ACTION_RELEASE["version"],
    }
    if kind == "analysis":
        return snap
    profile = db.execute("SELECT * FROM profiles WHERE pet_id=?", (pet_id,)).fetchone()
    if profile["photo_signature"] != snap["photo_signature"]:
        raise HTTPException(409, "Approve an analysis of the current photographs first")
    snap.update(
        profile_version=profile["version"], features=json.loads(profile["features"])
    )
    approved = db.execute(
        "SELECT j.result FROM profile_versions v JOIN jobs j ON v.source='analysis:'||j.id "
        "WHERE v.pet_id=? ORDER BY v.version DESC LIMIT 1",
        (pet_id,),
    ).fetchone()
    if approved:
        evidence = json.loads(approved["result"])
        snap["unknown"] = evidence.get("unknown", [])
        snap["warnings"] = evidence.get("warnings", [])
    if kind in ("views", "animation"):
        parents = ["master"] if kind == "views" else ["master", "views"]
        for parent in parents:
            asset = db.execute(
                "SELECT a.id,j.snapshot FROM assets a JOIN jobs j ON a.job_id=j.id "
                "WHERE a.pet_id=? AND a.kind=? AND a.active=1",
                (pet_id, parent),
            ).fetchone()
            if (
                not asset
                or json.loads(asset["snapshot"]).get("profile_version")
                != profile["version"]
            ):
                raise HTTPException(409, f"Approve a matching {parent} asset first")
            snap[parent] = asset["id"]
    return snap


def assert_current(db, job):
    pet = pet_for(db, job["user_id"], job["pet_id"])
    current = snapshot(db, pet, job["kind"])
    previous = json.loads(job["snapshot"])
    if any(previous.get(k) != v for k, v in current.items()):
        raise HTTPException(
            409,
            "Source photographs, identity or approved references changed. Create a new job.",
        )
    if (
        previous.get("repair_asset")
        and not db.execute(
            "SELECT 1 FROM assets WHERE id=? AND active=1", (previous["repair_asset"],)
        ).fetchone()
    ):
        raise HTTPException(
            409, "The original animation version changed before frame repair"
        )


def submit(db, user, data, source="provider", extra=None):
    from twin.generation import action_spec

    pet = pet_for(db, user, data.pet_id)
    action = data.action if data.kind == "animation" else ""
    direction = data.direction if data.kind == "animation" else ""
    if action:
        try:
            action_spec(pet["species"], action)
        except (KeyError, ValueError):
            raise HTTPException(422, "Unsupported action for this species") from None
    parameters = digest(
        [
            data.pet_id,
            data.kind,
            action,
            direction,
            data.priority,
            data.force,
            data.issue,
            data.repair_index,
            source,
            extra,
        ]
    )
    if data.idempotency_key:
        receipt = db.execute(
            "SELECT * FROM request_keys WHERE user_id=? AND key=?",
            (user, data.idempotency_key),
        ).fetchone()
        if receipt:
            if receipt["parameters"] != parameters:
                raise HTTPException(
                    409, "Idempotency key already used for a different request"
                )
            return job_for(db, user, receipt["job_id"]), False
    snap = snapshot(db, pet, data.kind)
    if action and source == "provider" and data.repair_index is None:
        start_pose = action_spec(pet["species"], action)["startPose"]
        guides = []
        candidates = db.execute(
            "SELECT id,action FROM assets WHERE pet_id=? AND kind='animation' AND direction=? AND action!=? AND active=1",
            (pet["id"], direction, action),
        )
        for candidate in candidates:
            spec = action_spec(pet["species"], candidate["action"])
            if spec["endPose"] == start_pose:
                rank = (
                    0
                    if spec["loopMode"] == "transition"
                    else 1
                    if candidate["action"] == "idle"
                    else 2
                )
                guides.append((rank, candidate["action"], candidate["id"]))
        if guides:
            snap["pose_guide"] = min(guides)[2]
    if data.repair_index is not None:
        if data.kind != "animation" or source != "provider":
            raise HTTPException(422, "Only a published animation frame can be repaired")
        active = db.execute(
            "SELECT a.id,a.files,j.snapshot FROM assets a JOIN jobs j ON j.id=a.job_id "
            "WHERE a.pet_id=? AND a.kind='animation' AND a.action=? AND a.direction=? AND a.active=1",
            (pet["id"], action, direction),
        ).fetchone()
        if not active:
            raise HTTPException(409, "Publish the original animation first")
        manifest = json.loads(
            (base() / "assets" / pet["id"] / active["id"] / "manifest.json").read_text(
                "utf-8"
            )
        )
        if data.repair_index >= manifest["frameCount"]:
            raise HTTPException(422, "Frame index exceeds the length of the clip")
        snap.update(
            repair_asset=active["id"],
            repair_index=data.repair_index,
            layout=json.loads(active["snapshot"]).get("layout", {}),
        )
    if data.issue:
        snap["issue"] = data.issue
    snap.update(extra or {})
    provider_config = (
        [os.getenv("OPENAI_VISION_MODEL")]
        if data.kind == "analysis"
        else [
            os.getenv("OPENAI_IMAGE_MODEL"),
            os.getenv("OPENAI_IMAGE_SIZE", "1024x1024"),
            os.getenv("OPENAI_IMAGE_QUALITY", "medium"),
            os.getenv("OPENAI_IMAGE_BACKGROUND", "transparent"),
        ]
    )
    fingerprint = digest(
        [
            snap,
            data.kind,
            action,
            direction,
            source,
            provider_config if source == "provider" else None,
        ]
    )
    if not data.force:
        row = db.execute(
            "SELECT j.* FROM jobs j LEFT JOIN assets a ON j.id=a.job_id WHERE j.pet_id=? AND j.fingerprint=? "
            "AND j.status NOT IN ('Failed','Cancelled') AND (j.status!='Completed' OR a.active=1 OR j.kind='analysis') "
            "ORDER BY j.created_at DESC LIMIT 1",
            (data.pet_id, fingerprint),
        ).fetchone()
        if row:
            if data.idempotency_key:
                db.execute(
                    "INSERT INTO request_keys VALUES(?,?,?,?)",
                    (user, data.idempotency_key, row["id"], parameters),
                )
            return row, False
    recent = db.execute(
        "SELECT count(*) FROM jobs WHERE user_id=? AND created_at>?",
        (user, now() - 86400),
    ).fetchone()[0]
    if recent >= int(os.getenv("TWIN_DAILY_JOBS", "120")):
        raise HTTPException(429, "Daily generation quota reached")
    key = uid()
    db.execute(
        "INSERT INTO jobs(id,user_id,pet_id,kind,action,direction,status,fingerprint,snapshot,priority,key,"
        "source,available,created_at,updated_at) VALUES(?,?,?,?,?,?,'Pending',?,?,?,?,?,?,?,?)",
        (
            key,
            user,
            data.pet_id,
            data.kind,
            action,
            direction,
            fingerprint,
            dump(snap),
            data.priority,
            data.idempotency_key,
            source,
            now(),
            now(),
            now(),
        ),
    )
    audit(db, user, "job.create", key)
    if data.idempotency_key:
        db.execute(
            "INSERT INTO request_keys VALUES(?,?,?,?)",
            (user, data.idempotency_key, key, parameters),
        )
    return job_for(db, user, key), True


@router.get("/catalog")
def catalog(species: Literal["cat", "dog"]):
    from twin.generation import ACTIONS, action_spec

    return {
        "species": species,
        "actions": [
            {"id": key, **action_spec(species, key)}
            for key, value in ACTIONS.items()
            if value["species"] in ("both", species)
        ],
    }


@router.post("/jobs", status_code=202)
def create_job(data: RequestJob, user: User):
    with connection(True) as db:
        return public_job(submit(db, user, data)[0])


@router.post("/pets/{pet_id}/imports", status_code=202)
def import_asset(
    pet_id: str,
    user: User,
    kind: Kind = Form(...),
    file: UploadFile = File(...),
    action: str = Form("idle", max_length=48),
    direction: Direction = Form("right"),
    columns: int | None = Form(None, ge=1, le=64),
    rows: int | None = Form(None, ge=1, le=64),
    frame_count: int | None = Form(None, ge=1, le=64),
    provenance: str | None = Form(None, max_length=24576),
):
    with connection() as db:
        pet_for(db, user, pet_id)
    data = bounded_upload(
        file.file, 64 * 1024 if kind == "analysis" else 24 * 1024 * 1024
    )
    if kind == "analysis":
        try:
            result = json.loads(data)
            if not isinstance(result, dict) or not isinstance(
                result.get("features"), dict
            ):
                raise ValueError
            bounded_json(result["features"])
        except (ValueError, RecursionError, UnicodeDecodeError):
            raise HTTPException(
                422, "Expected a photo analysis JSON object containing features"
            ) from None
    extra = {
        "input_hash": hashlib.sha256(data).hexdigest(),
        "layout": {
            k: v
            for k, v in dict(
                columns=columns, rows=rows, frame_count=frame_count
            ).items()
            if v is not None
        },
    }
    if any(extra["layout"].values()) and kind != "animation":
        raise HTTPException(422, "A frame layout applies only to animations")
    if provenance:
        try:
            declared = json.loads(provenance)
            if (
                not isinstance(declared, dict)
                or not declared
                or len(dump(declared).encode()) > 24576
            ):
                raise ValueError
        except (ValueError, RecursionError):
            raise HTTPException(
                422, "Provenance must be a JSON object of up to 24 KiB"
            ) from None
        extra["declared"] = declared
    dest = None
    try:
        with connection(True) as db:
            row, created = submit(
                db,
                user,
                RequestJob(
                    pet_id=pet_id, kind=kind, action=action, direction=direction
                ),
                "import",
                extra,
            )
            if created:
                dest = base() / "imports" / pet_id / row["id"]
                dest.parent.mkdir(exist_ok=True)
                dest.write_bytes(data)
            return public_job(row)
    except BaseException:
        if dest:
            dest.unlink(missing_ok=True)
        raise


@router.get("/jobs")
def list_jobs(user: User, pet_id: str | None = None):
    with connection() as db:
        if pet_id:
            pet_for(db, user, pet_id)
        return [
            public_job(r)
            for r in db.execute(
                "SELECT * FROM jobs WHERE user_id=? AND (? IS NULL OR pet_id=?) ORDER BY created_at DESC,rowid DESC",
                (user, pet_id, pet_id),
            )
        ]


@router.get("/jobs/{job_id}")
def job(job_id: str, user: User):
    with connection() as db:
        data = public_job(job_for(db, user, job_id))
        attempts = [
            dict(r)
            for r in db.execute(
                "SELECT a.ordinal,started_at,ended_at,outcome,details,u.record AS metering "
                "FROM attempts a LEFT JOIN usage_records u ON a.job_id=u.job_id AND a.ordinal=u.ordinal "
                "WHERE a.job_id=? ORDER BY a.ordinal",
                (job_id,),
            )
        ]
        for attempt in attempts:
            if attempt["metering"]:
                attempt["metering"] = json.loads(attempt["metering"])
        return {**data, "attempts": attempts}


@router.post("/jobs/{job_id}/approve")
def approve(job_id: str, user: User):
    with connection(True) as db:
        row = job_for(db, user, job_id)
        if row["status"] == "Completed":
            return public_job(row)
        if row["status"] != "AwaitingReview":
            raise HTTPException(409, "Job is not awaiting review")
        assert_current(db, row)
        if row["kind"] == "analysis":
            result = json.loads(row["result"])
            if (
                result.get("usable") is not True
                or result.get("samePet") == "no"
                or result.get("species") != json.loads(row["snapshot"])["species"]
            ):
                raise HTTPException(
                    409, "Photographs need revision before identity approval"
                )
            write_profile(
                db,
                row["pet_id"],
                result["features"],
                "analysis:" + job_id,
                photo_signature(db, row["pet_id"]),
            )
        else:
            asset = db.execute(
                "SELECT * FROM assets WHERE job_id=?", (job_id,)
            ).fetchone()
            if json.loads(asset["quality"]).get("status") == "fail":
                raise HTTPException(409, "The quality report contains blocking errors")
            activate(db, asset)
        db.execute(
            "UPDATE jobs SET status='Completed',updated_at=? WHERE id=?",
            (now(), job_id),
        )
        audit(db, user, "job.approve", job_id)
        return public_job(job_for(db, user, job_id))


@router.post("/jobs/{job_id}/cancel")
def cancel(job_id: str, user: User):
    with connection(True) as db:
        row = job_for(db, user, job_id)
        if row["status"] not in (*RUNNING, "Pending", "Cancelled"):
            raise HTTPException(409, "This job cannot be cancelled")
        db.execute(
            "UPDATE jobs SET status='Cancelled',lease=NULL,expires=NULL,updated_at=? WHERE id=?",
            (now(), job_id),
        )
        db.execute(
            "UPDATE attempts SET ended_at=?,outcome='Cancelled' WHERE job_id=? AND ended_at IS NULL",
            (now(), job_id),
        )
        audit(db, user, "job.cancel", job_id)
        return public_job(job_for(db, user, job_id))


@router.post("/jobs/{job_id}/reject")
def reject(job_id: str, user: User):
    with connection(True) as db:
        if job_for(db, user, job_id)["status"] != "AwaitingReview":
            raise HTTPException(409, "Job is not awaiting review")
        db.execute("UPDATE assets SET status='rejected' WHERE job_id=?", (job_id,))
        db.execute(
            "UPDATE jobs SET status='Failed',error='Rejected during review',updated_at=? WHERE id=?",
            (now(), job_id),
        )
        audit(db, user, "job.reject", job_id)
        return public_job(job_for(db, user, job_id))


@router.post("/jobs/{job_id}/retry", status_code=202)
def retry(job_id: str, user: User):
    with connection(True) as db:
        row = job_for(db, user, job_id)
        if row["status"] not in ("Failed", "Cancelled"):
            raise HTTPException(409, "Only failed or cancelled jobs can be retried")
        assert_current(db, row)
        # Keep each review and its immutable asset in history.
        snap = json.loads(row["snapshot"])
        data = RequestJob(
            pet_id=row["pet_id"],
            kind=row["kind"],
            action=row["action"],
            direction=row["direction"] or "right",
            priority=row["priority"],
            force=True,
            repair_index=snap.get("repair_index"),
            issue=snap.get("issue"),
        )
        extra = {
            k: snap[k]
            for k in (
                "layout",
                "input_hash",
                "declared",
                "pose_guide",
            )
            if k in snap
        }
        fresh, _ = submit(db, user, data, row["source"], extra)
        if row["source"] == "import":
            path = base() / "imports" / row["pet_id"]
            (path / fresh["id"]).write_bytes((path / job_id).read_bytes())
        return public_job(fresh)
