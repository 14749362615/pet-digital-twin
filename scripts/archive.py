"""Back up an offline data directory; restore only to a new directory."""
import argparse
import hashlib
import json
import os
import sqlite3
import tempfile
import zipfile
from contextlib import closing
from pathlib import Path


def checksum(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def names(data):
    yield "twin.sqlite3"
    for kind in ("photos", "assets", "imports"):
        for path in sorted((data / kind).rglob("*")):
            if path.is_symlink():
                raise ValueError(f"Symbolic link in storage: {path}")
            if path.is_file():
                yield path.relative_to(data).as_posix()


def check_database(path):
    with closing(sqlite3.connect(f"{path.resolve().as_uri()}?mode=ro", uri=True)) as db:
        if db.execute("PRAGMA integrity_check").fetchone()[0] != "ok":
            raise ValueError("Database integrity check failed")


def backup(source, archive):
    source, archive = source.resolve(), archive.resolve()
    if not (source / "twin.sqlite3").is_file() or archive.is_relative_to(source):
        raise ValueError("Select an initialized data directory and an archive outside it")
    if archive.exists():
        raise FileExistsError(archive)
    with tempfile.TemporaryDirectory(dir=archive.parent) as scratch:
        temp = Path(scratch)
        database = source / "twin.sqlite3"
        db_copy = temp / "twin.sqlite3"
        # Fence database writers while copying SQLite and the corresponding external media.
        # The offline command also avoids racing cleanup of retired files.
        lock = sqlite3.connect(database, timeout=15, isolation_level=None)
        try:
            lock.execute("BEGIN IMMEDIATE")
            with closing(sqlite3.connect(database)) as db, closing(sqlite3.connect(db_copy)) as target:
                db.backup(target)
            check_database(db_copy)
            hashes = {}
            with zipfile.ZipFile(temp / "backup.zip", "x", zipfile.ZIP_DEFLATED) as output:
                for name in names(source):
                    path = db_copy if name == "twin.sqlite3" else source / name
                    hashes[name] = checksum(path)
                    output.write(path, name)
                output.writestr("backup.json", json.dumps({"version": 1, "sha256": hashes}, sort_keys=True))
        finally:
            lock.close()
        # Link an already complete file, with exclusive-create semantics.
        os.link(temp / "backup.zip", archive)


def restore(archive, destination):
    destination = destination.resolve()
    if destination.exists():
        raise FileExistsError("Restore requires a new destination directory")
    with tempfile.TemporaryDirectory(dir=destination.parent) as scratch:
        work = Path(scratch) / "restore"
        work.mkdir()
        with zipfile.ZipFile(archive) as z:
            manifest = json.loads(z.read("backup.json"))
            files = manifest["sha256"]
            if manifest.get("version") != 1 or "twin.sqlite3" not in files:
                raise ValueError("Unsupported backup")
            for name, expected in files.items():
                path = (work / name).resolve()
                if not path.is_relative_to(work) or name != path.relative_to(work).as_posix():
                    raise ValueError("Unexpected archive path")
                if name != "twin.sqlite3" and name.split("/")[0] not in {"photos","imports","assets"}:
                    raise ValueError("Unexpected archive entry")
                path.parent.mkdir(parents=True, exist_ok=True)
                with z.open(name) as entry, path.open("xb") as out:
                    while chunk := entry.read(1024 * 1024):
                        out.write(chunk)
                if checksum(path) != expected:
                    raise ValueError(f"Corrupt archive member: {name}")
        check_database(work / "twin.sqlite3")
        work.rename(destination)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("operation", choices=("backup", "restore"))
    p.add_argument("source", type=Path)
    p.add_argument("destination", type=Path)
    args = p.parse_args()
    (backup if args.operation == "backup" else restore)(args.source, args.destination)
    print(args.destination.resolve())


if __name__ == "__main__":
    main()

