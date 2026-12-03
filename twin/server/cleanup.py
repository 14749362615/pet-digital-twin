"""Durable deletion queue, including files locked by a concurrent Windows reader."""

import logging
import shutil

from .store import base, connection, now

log = logging.getLogger("twin.cleanup")


def enqueue(db, pet_id, photo_id=""):
    db.execute(
        "INSERT OR IGNORE INTO cleanup_queue VALUES(?,?,?)", (pet_id, photo_id, now())
    )


def remove_files(pet_id, photo_id=""):
    try:
        if photo_id:
            (base() / "photos" / pet_id / photo_id).unlink(missing_ok=True)
        else:
            for name in ("assets", "photos", "imports"):
                folder = base() / name / pet_id
                if folder.is_dir():
                    shutil.rmtree(folder)
    except FileNotFoundError:
        # Another process can consume the same deletion; recheck on its next pass.
        return
    except OSError as exc:
        log.warning(
            "Private file cleanup deferred for %s (%s)", pet_id, type(exc).__name__
        )
        return
    with connection(True) as db:
        db.execute(
            "DELETE FROM cleanup_queue WHERE pet_id=? AND photo_id=?",
            (pet_id, photo_id),
        )


def sweep():
    with connection() as db:
        queue = list(
            db.execute(
                "SELECT pet_id,photo_id FROM cleanup_queue ORDER BY requested LIMIT 32"
            )
        )
    for row in queue:
        remove_files(*row)
