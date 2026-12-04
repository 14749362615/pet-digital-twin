import hashlib
import json
import os
import sqlite3
import time
import uuid
from contextlib import contextmanager
from pathlib import Path

from fastapi import HTTPException


def base() -> Path:
    return Path(os.environ.get("TWIN_DATA_DIR", "var")).resolve()


def now() -> int:
    return int(time.time())


def uid() -> str:
    return uuid.uuid4().hex


def dump(value) -> str:
    return json.dumps(
        value,
        ensure_ascii=False,
        sort_keys=True,
        separators=(",", ":"),
        allow_nan=False,
    )


def digest(value) -> str:
    return hashlib.sha256(dump(value).encode()).hexdigest()


def connect():
    db = sqlite3.connect(base() / "twin.sqlite3", timeout=15, isolation_level=None)
    db.row_factory = sqlite3.Row
    db.execute("PRAGMA foreign_keys=ON")
    return db


def initialize():
    base().mkdir(mode=0o700, parents=True, exist_ok=True)
    for name in ("photos", "assets", "imports", "scratch"):
        (base() / name).mkdir(mode=0o700, exist_ok=True)
    db = connect()
    try:
        db.execute("PRAGMA journal_mode=WAL")
        db.execute("BEGIN IMMEDIATE")
        version = db.execute("PRAGMA user_version").fetchone()[0]
        migrations = ("schema.sql", "schema_v2.sql", "schema_v3.sql", "schema_v4.sql", "schema_v5.sql")
        if version > len(migrations):
            raise RuntimeError("Database schema is newer than this application")
        for index, filename in enumerate(migrations[version:], version + 1):
            statement = ""
            for line in (
                Path(__file__).with_name(filename).read_text("utf-8").splitlines(True)
            ):
                statement += line
                if sqlite3.complete_statement(statement):
                    db.execute(statement)
                    statement = ""
            if statement.strip():
                raise RuntimeError(f"Incomplete migration statement in {filename}")
            if filename == "schema_v5.sql":
                for row in db.execute("SELECT id,pet_id FROM assets WHERE kind='animation'"):
                    path = base() / "assets" / row["pet_id"] / row["id"] / "manifest.json"
                    try:
                        meta = json.loads(path.read_bytes())
                    except (FileNotFoundError, ValueError):
                        continue
                    if isinstance(meta, dict) and isinstance(meta.get("startPose"), str):
                        db.execute("UPDATE assets SET start_pose=? WHERE id=?", (meta["startPose"], row["id"]))
            db.execute(f"PRAGMA user_version={index}")
        db.commit()
    except BaseException:
        db.rollback()
        raise
    finally:
        db.close()


@contextmanager
def connection(write=False):
    db = connect()
    try:
        db.execute("BEGIN IMMEDIATE" if write else "BEGIN")
        yield db
        db.commit()
    except BaseException:
        db.rollback()
        raise
    finally:
        db.close()


def require(row, detail="Resource not found"):
    if row is None:
        raise HTTPException(404, detail)
    return row


def pet_for(db, user, pet_id):
    return require(
        db.execute(
            "SELECT * FROM pets WHERE id=? AND user_id=?", (pet_id, user)
        ).fetchone()
    )


def job_for(db, user, job_id):
    return require(
        db.execute(
            "SELECT * FROM jobs WHERE id=? AND user_id=?", (job_id, user)
        ).fetchone()
    )


def asset_for(db, user, asset_id):
    return require(
        db.execute(
            "SELECT a.* FROM assets a JOIN pets p ON p.id=a.pet_id WHERE a.id=? AND p.user_id=?",
            (asset_id, user),
        ).fetchone()
    )


def audit(db, user, event, target):
    db.execute(
        "INSERT INTO audit_logs(user_id,event,target,created_at) VALUES(?,?,?,?)",
        (user, event, target, now()),
    )


def write_profile(db, pet_id, features, source, signature):
    stamp = now()
    db.execute(
        "UPDATE profiles SET features=?,photo_signature=?,version=version+1,updated_at=? WHERE pet_id=?",
        (dump(features), signature, stamp, pet_id),
    )
    db.execute(
        "INSERT INTO profile_versions SELECT pet_id,version,features,?,updated_at FROM profiles WHERE pet_id=?",
        (source, pet_id),
    )


def photo_signature(db, pet_id):
    return digest(
        [
            r[0]
            for r in db.execute(
                "SELECT sha256 FROM photos WHERE pet_id=? ORDER BY id", (pet_id,)
            )
        ]
    )
