import sqlite3
import zipfile
from contextlib import closing

import pytest

from scripts.archive import backup, restore
from twin.server.store import connect, initialize


def test_backup_restore_verifies_content_and_preserves_existing_data(tmp_path, monkeypatch):
    data = tmp_path / "data"
    monkeypatch.setenv("TWIN_DATA_DIR", str(data))
    initialize()
    original = data / "photos/example/photo"
    original.parent.mkdir()
    original.write_bytes(b"public example bytes")
    archive = tmp_path / "snapshot.zip"
    backup(data, archive)
    with pytest.raises(FileExistsError):
        backup(data, archive)
    restored = tmp_path / "restored"
    restore(archive, restored)
    assert (restored / "photos/example/photo").read_bytes() == original.read_bytes()
    with closing(sqlite3.connect(restored / "twin.sqlite3")) as db, closing(connect()) as src:
        assert db.execute("PRAGMA user_version").fetchone()[0] == src.execute("PRAGMA user_version").fetchone()[0]
    with pytest.raises(FileExistsError):
        restore(archive, restored)
    damaged = tmp_path / "damaged.zip"
    with zipfile.ZipFile(archive) as src, zipfile.ZipFile(damaged, "w") as dst:
        for name in src.namelist():
            dst.writestr(name, b"damaged" if name.endswith("/photo") else src.read(name))
    with pytest.raises(ValueError, match="Corrupt archive"):
        restore(damaged, tmp_path / "unpublished")
    assert not (tmp_path / "unpublished").exists()

