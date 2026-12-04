"""Durable job consumer. Publication and review are separate transactions."""

import argparse
import hashlib
import json
import logging
import os
import shutil
import threading
import time
from pathlib import Path
from tempfile import TemporaryDirectory

import httpx
from fastapi import HTTPException
from PIL import Image

from .jobs import assert_current
from .cleanup import sweep
from .metering import metering
from .store import base, connection, dump, initialize, now, uid

log = logging.getLogger("twin.worker")
LEASE_SECONDS = 90
MAX_ATTEMPTS = 3


class LeaseLost(RuntimeError):
    pass


def claim():
    with connection(True) as db:
        stamp = now()
        for row in db.execute(
            "SELECT id,attempt FROM jobs WHERE lease IS NOT NULL AND expires<=?",
            (stamp,),
        ).fetchall():
            exhausted = row["attempt"] >= MAX_ATTEMPTS
            db.execute(
                "UPDATE jobs SET status=?,error='Worker lease expired',lease=NULL,expires=NULL,updated_at=? WHERE id=?",
                ("Failed" if exhausted else "Pending", stamp, row["id"]),
            )
            db.execute(
                "UPDATE attempts SET outcome='Expired',ended_at=? WHERE job_id=? AND ended_at IS NULL",
                (stamp, row["id"]),
            )
        max_user = max(1, int(os.getenv("TWIN_USER_CONCURRENCY", "2")))
        row = db.execute(
            "SELECT j.*,j.rowid AS sequence FROM jobs j WHERE j.status='Pending' AND j.available<=? "
            "AND (SELECT count(*) FROM jobs b WHERE b.user_id=j.user_id AND b.lease IS NOT NULL)<? "
            "ORDER BY j.priority DESC,j.rowid LIMIT 1",
            (stamp, max_user),
        ).fetchone()
        if not row:
            return None
        token = uid()
        attempt = row["attempt"] + 1
        first = (
            "Analyzing"
            if row["kind"] == "analysis"
            else "Generating"
            if row["source"] == "provider"
            else "Processing"
        )
        db.execute(
            "UPDATE jobs SET lease=?,expires=?,attempt=?,status=?,error=NULL,updated_at=? WHERE id=?",
            (token, stamp + LEASE_SECONDS, attempt, first, stamp, row["id"]),
        )
        db.execute(
            "INSERT INTO attempts(job_id,ordinal,started_at) VALUES(?,?,?)",
            (row["id"], attempt, stamp),
        )
        version = db.execute(
            "SELECT count(*) FROM jobs WHERE pet_id=? AND kind=? AND action=? AND direction=? AND rowid<=?",
            (
                row["pet_id"],
                row["kind"],
                row["action"],
                row["direction"],
                row["sequence"],
            ),
        ).fetchone()[0]
        return {**dict(row), "lease": token, "attempt": attempt, "version": version}


def stage(job, status):
    with connection(True) as db:
        if not db.execute(
            "UPDATE jobs SET status=?,updated_at=? WHERE id=? AND lease=? AND expires>?",
            (status, now(), job["id"], job["lease"], now()),
        ).rowcount:
            raise LeaseLost()


def heartbeat(job, stop):
    deadline = time.monotonic() + max(
        LEASE_SECONDS, int(os.getenv("TWIN_JOB_TIMEOUT", "900"))
    )
    while not stop.wait(LEASE_SECONDS / 3) and time.monotonic() < deadline:
        try:
            with connection(True) as db:
                if not db.execute(
                    "UPDATE jobs SET expires=? WHERE id=? AND lease=? AND expires>?",
                    (now() + LEASE_SECONDS, job["id"], job["lease"], now()),
                ).rowcount:
                    return
        except OSError:
            log.exception("heartbeat failed for %s", job["id"])


def validate_import_analysis(result, species, photo_count):
    if (
        not isinstance(result, dict)
        or not isinstance(result.get("features"), dict)
        or not result["features"]
    ):
        raise ValueError("Analysis requires documented photograph features")
    if (
        result.get("species") not in ("cat", "dog", "unsupported", "unknown")
        or type(result.get("usable")) is not bool
    ):
        raise ValueError("Analysis requires species and a boolean usable flag")
    if (
        result.get("samePet") not in ("yes", "no", "unknown")
        or not isinstance(result.get("unknown"), list)
        or not isinstance(result.get("warnings"), list)
    ):
        raise ValueError(
            "Analysis requires a samePet assessment, unknown traits and warnings"
        )
    photos = result.get("photos")
    if (
        not isinstance(photos, list)
        or len(photos) != photo_count
        or any(not isinstance(p, dict) for p in photos)
    ):
        raise ValueError("Analysis must document each uploaded photograph")
    if (
        result["species"] != species
        or result["samePet"] == "no"
        or any(
            p.get("isPhotograph") is not True or p.get("animalCount") != 1
            for p in photos
        )
    ):
        result["usable"] = False
        result["warnings"].append(
            "Upload clear photographs of the same single cat or dog"
        )
    return result


def record_files(output):
    files = []
    for path in sorted(output.rglob("*")):
        if path.is_file():
            with path.open("rb") as stream:
                sha = hashlib.file_digest(stream, "sha256").hexdigest()
            files.append(
                {
                    "name": path.relative_to(output).as_posix(),
                    "sha256": sha,
                    "size": path.stat().st_size,
                }
            )
    return files


def record_usage(job, kind, generation):
    record = metering(job["source"], kind, generation)
    with connection(True) as db:
        db.execute(
            "INSERT OR REPLACE INTO usage_records SELECT job_id,ordinal,?,? FROM attempts "
            "WHERE job_id=? AND ordinal=?",
            (dump(record), now(), job["id"], job["attempt"]),
        )
    return record


def process(job, work, provider):
    from twin.pipeline import (
        process_animation,
        split_reference_views,
        validate_reference,
    )
    from twin.generation import OpenAIProvider

    snap = json.loads(job["snapshot"])
    pet_id, kind, species = job["pet_id"], job["kind"], snap["species"]
    photos = [base() / "photos" / pet_id / p for p in snap["photos"]]
    source = base() / "imports" / pet_id / job["id"]
    provenance = {
        "provider": "external-import",
        "inputSha256": snap.get("input_hash"),
        "styleVersion": snap["style"],
    }
    if snap.get("declared"):
        provenance["declared"] = snap["declared"]
    if job["source"] == "provider":
        provider = provider or OpenAIProvider.from_env()
    if kind == "analysis":
        if job["source"] == "import":
            result = validate_import_analysis(
                json.loads(source.read_bytes()), species, len(photos)
            )
            result["generation"] = {
                **provenance,
                "sourceRecord": result.get("generation", result.get("provenance", {})),
            }
        else:
            result = provider.analyze(photos, species)
        result.setdefault("generation", {})["metering"] = record_usage(
            job, kind, result.get("generation", {})
        )
        stage(job, "Validating")
        return result, None, None, None
    asset_root = base() / "assets" / pet_id
    master = asset_root / snap["master"] / "image.png" if snap.get("master") else None
    references = (
        [asset_root / snap["views"] / "image.png"] if snap.get("views") else None
    )
    repair = snap.get("repair_asset")
    pose_reference = None
    if snap.get("pose_guide"):
        guide_root = asset_root / snap["pose_guide"]
        guide = json.loads((guide_root / "manifest.json").read_text("utf-8"))
        pose_reference = guide_root / "frames" / f"{guide['frameCount'] - 1:03}.png"
    if job["source"] == "provider":
        params = {
            "action": job["action"] or "idle",
            "direction": job["direction"] or "right",
        }
        if snap.get("issue"):
            params["issue"] = snap["issue"]
        if pose_reference:
            params["pose_reference"] = pose_reference
        if repair:
            params.update(
                repair_index=snap["repair_index"],
                repair_sheet=asset_root / repair / "atlas.png",
            )
        content, provenance = provider.generate(
            "repair" if repair else "references" if kind == "views" else kind,
            photos,
            species,
            {
                "features": snap["features"],
                "unknown": snap.get("unknown", []),
                "warnings": snap.get("warnings", []),
            },
            master,
            references,
            **params,
        )
        source = work / "generation.png"
        source.write_bytes(content)
    provenance["metering"] = record_usage(job, "repair" if repair else kind, provenance)
    stage(job, "Processing")
    output = work / "output"
    output.mkdir()
    if kind == "animation":
        args = dict(
            pet_id=pet_id,
            action=job["action"],
            species=species,
            direction=job["direction"],
            version=job["version"],
            reference=master,
            **snap.get("layout", {}),
        )
        if repair:
            from twin.pipeline import repair_animation

            repair_animation(
                asset_root / repair, source, output, index=snap["repair_index"], **args
            )
        else:
            if pose_reference:
                args["pose_reference"] = pose_reference
            process_animation(source, output, **args)
        quality = json.loads((output / "quality.json").read_text("utf-8"))
    else:
        quality = validate_reference(source, multi=kind == "views")
        if quality.get("status") == "fail":
            raise ValueError(
                "; ".join(quality.get("errors", []))
                or "Reference failed quality checks"
            )
        from twin.pipeline.ingest import extract_sprite, read_still

        with Image.open(source) as img:
            image_format = img.format.lower()
        extract_sprite(read_still(source)).save(output / "image.png")
        shutil.copyfile(source, output / ("raw-original." + image_format))
        if kind == "views":
            split_reference_views(output / "image.png", output)
        (output / "quality.json").write_text(dump(quality), "utf-8")
    stage(job, "Validating")
    provenance.update(
        source=job["source"],
        photoIds=snap["photos"],
        profileVersion=snap.get("profile_version"),
        masterId=snap.get("master"),
        viewsId=snap.get("views"),
    )
    (output / "generation.json").write_text(dump(provenance), "utf-8")
    return {}, output, quality, provenance


def publish(job, result, output, quality, provenance):
    destination = None
    files = record_files(output) if output else []
    start_pose = None
    if output and job["kind"] == "animation":
        start_pose = json.loads((output / "manifest.json").read_bytes())["startPose"]
    try:
        with connection(True) as db:
            row = db.execute(
                "SELECT * FROM jobs WHERE id=? AND lease=? AND expires>?",
                (job["id"], job["lease"], now()),
            ).fetchone()
            if not row:
                raise LeaseLost()
            assert_current(db, row)
            if output:
                key = uid()
                destination = base() / "assets" / job["pet_id"] / key
                destination.parent.mkdir(exist_ok=True)
                output.rename(destination)
                db.execute(
                    "INSERT INTO assets(id,pet_id,job_id,kind,action,direction,version,status,active,files,quality,provenance,created_at,start_pose) "
                    "VALUES(?,?,?,?,?,?,?,'review',0,?,?,?,?,?)",
                    (
                        key,
                        job["pet_id"],
                        job["id"],
                        job["kind"],
                        job["action"],
                        job["direction"],
                        job["version"],
                        dump(files),
                        dump(quality),
                        dump(provenance),
                        now(),
                        start_pose,
                    ),
                )
                result = {"asset_id": key}
            db.execute(
                "UPDATE jobs SET status='AwaitingReview',result=?,updated_at=?,lease=NULL,expires=NULL WHERE id=?",
                (dump(result), now(), job["id"]),
            )
            db.execute(
                "UPDATE attempts SET outcome='AwaitingReview',ended_at=?,details=? WHERE job_id=? AND ordinal=?",
                (
                    now(),
                    dump(
                        (provenance or result.get("generation", {})).get("metering", {})
                    ),
                    job["id"],
                    job["attempt"],
                ),
            )
    except BaseException:
        if destination and destination.exists():
            shutil.rmtree(destination)
        raise


def failure(job, exc):
    retryable = isinstance(exc, (httpx.TransportError, TimeoutError))
    if isinstance(exc, httpx.HTTPStatusError):
        code = exc.response.status_code
        message = f"AI provider returned HTTP {code}"
        retryable = code >= 500 or code in (408, 429)
    elif isinstance(exc, (ValueError, RuntimeError)):
        message = str(exc)[:500]
    elif isinstance(exc, HTTPException):
        message = str(exc.detail)
    else:
        message = "Provider or storage operation failed (" + type(exc).__name__ + ")"
    status = "Pending" if retryable and job["attempt"] < MAX_ATTEMPTS else "Failed"
    with connection(True) as db:
        changed = db.execute(
            "UPDATE jobs SET status=?,error=?,updated_at=?,available=?,lease=NULL,expires=NULL "
            "WHERE id=? AND lease=?",
            (
                status,
                message,
                now(),
                now() + 2 ** job["attempt"],
                job["id"],
                job["lease"],
            ),
        ).rowcount
        if changed:
            db.execute(
                "UPDATE attempts SET outcome=?,ended_at=?,details=? WHERE job_id=? AND ordinal=?",
                (status, now(), message, job["id"], job["attempt"]),
            )
    log.warning(
        json.dumps(
            {
                "event": "job.error",
                "job": job["id"],
                "type": type(exc).__name__,
                "state": status,
            }
        )
    )


def run_once(provider=None):
    job = claim()
    if not job:
        return False
    stop = threading.Event()
    renewal = threading.Thread(target=heartbeat, args=(job, stop), daemon=True)
    renewal.start()
    try:
        with connection() as db:
            assert_current(db, job)
        with TemporaryDirectory(dir=base() / "scratch", prefix="job-") as temp:
            publish(job, *process(job, Path(temp), provider))
    except LeaseLost:
        log.info("Lease no longer active for %s", job["id"])
    except Exception as exc:
        failure(job, exc)
    finally:
        stop.set()
        renewal.join()
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--once", action="store_true")
    options = parser.parse_args()
    logging.basicConfig(level=logging.INFO, format="%(message)s")
    initialize()
    while True:
        sweep()
        worked = run_once()
        if options.once:
            return
        if not worked:
            time.sleep(1)


if __name__ == "__main__":
    main()
