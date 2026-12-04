"""API through review and Unity catalog using clearly identified test artwork."""

import concurrent.futures
import io
import json
import zipfile
from pathlib import Path

import httpx
import pytest
from fastapi.testclient import TestClient
from PIL import Image, ImageDraw

from twin.server import worker
from twin.server.app import app
from twin.server.store import base, connection, now


@pytest.fixture
def client(tmp_path, monkeypatch):
    monkeypatch.setenv("TWIN_DATA_DIR", str(tmp_path))
    with TestClient(app) as client:
        yield client


def signup(client, email="owner@example.test"):
    response = client.post(
        "/api/auth/register",
        json={"email": email, "password": "integration-passphrase"},
    )
    assert response.status_code == 201, response.text
    return {"Authorization": "Bearer " + response.json()["token"]}


def image(columns=1, rows=1, color="#ab7552"):
    sheet = Image.new("RGBA", (64 * columns, 64 * rows))
    draw = ImageDraw.Draw(sheet)
    for i in range(columns * rows):
        x, y = (i % columns) * 64, (i // columns) * 64
        draw.ellipse((x + 13, y + 12 + i % 3, x + 48, y + 49), fill=color)
    buffer = io.BytesIO()
    sheet.save(buffer, "PNG")
    return buffer.getvalue()


def test_atomic_pet_with_photo_is_private_and_retryable(client):
    owner = signup(client)
    other = signup(client, "outside@example.test")
    client.cookies.clear()
    fields = {"name": "小橘", "species": "cat", "request_id": "3f" * 16}
    payload = image()
    def submit(auth, data=fields, content=payload):
        return client.post("/api/pets/with-photo", headers=auth, data=data, files={"file": ("cat.png", content)})

    assert submit({}).status_code == 401
    assert submit(owner, content=b"not a photo").status_code == 422
    assert submit(owner, {**fields, "name": "   "}).status_code == 422
    assert client.get("/api/pets", headers=owner).json() == []
    assert not list((base() / "photos").iterdir())
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        responses = list(pool.map(lambda _: submit(owner), range(2)))
    assert [r.status_code for r in responses] == [201, 201]
    pet = responses[0].json()
    assert responses[1].json() == pet
    assert pet["name"] == fields["name"] and pet["habitat_status"] == "needs_standing_clip"
    assert submit(owner, {**fields, "name": "另一个名字"}).status_code == 409
    assert submit(owner, content=image(color="#eee111")).status_code == 409
    path = "/api/pets/" + pet["id"]
    assert client.get(path, headers=owner).json() == pet
    assert client.get("/api/pets", headers=owner).json() == [pet]
    photos = client.get(path + "/photos", headers=owner).json()
    assert len(photos) == 1
    assert client.get(photos[0]["url"], headers=owner).content == payload
    assert client.get(path, headers=other).status_code == 404
    assert client.get(photos[0]["url"], headers=other).status_code == 404
    assert submit(other).json()["id"] != pet["id"]
    assert client.delete(path + "/photos/" + photos[0]["id"], headers=owner).status_code == 200
    assert client.get(path, headers=owner).json()["habitat_status"] == "needs_photo"
    client.post(path + "/photos", headers=owner, files={"file": ("cat.png", payload)}).raise_for_status()
    assert client.get(path, headers=owner).json()["habitat_status"] == "needs_standing_clip"


def test_failure_after_photo_write_rolls_back_files_and_pet(client, monkeypatch):
    from twin.server import pets
    from fastapi import HTTPException

    owner = signup(client)
    original = pets.audit
    def reject_photo(db, user, event, key):
        if event == "photo.upload":
            raise HTTPException(503, "Simulated failed write")
        return original(db, user, event, key)
    monkeypatch.setattr(pets, "audit", reject_photo)
    result = client.post("/api/pets/with-photo", headers=owner,
                         data={"name": "Moon", "species": "dog", "request_id": "51" * 16},
                         files={"file": ("photo.png", image())})
    assert result.status_code == 503
    assert client.get("/api/pets", headers=owner).json() == []
    assert not list((base() / "photos").iterdir())


def test_home_routine_survives_layout_only_writes_and_rejoining(client):
    owner = signup(client)
    assert client.get("/api/world", headers=owner).json()["scene"] == "home"
    pet, _ = create(client, owner)
    routine = {
        "version": 1, "species": "cat", "rng": 4153992384, "current": "sleep",
        "startedUtc": 1800000000, "endsUtc": 1800003000, "simulatedUtc": 1800000150,
        "seconds": [0] * 13, "lastEndedUtc": [0] * 13, "recent": ["", "", "", ""],
    }
    place = {"pet_id": pet, "routine": routine}
    saved = client.put("/api/world", headers=owner, json={"pets": [place]})
    assert saved.json()["pets"][0]["routine"] == routine
    # Older native clients and the web layout editor only submit coordinates.
    newer = client.put("/api/world", headers=owner, json={"scene": "orchard", "pets": [{"pet_id": pet, "x": 3}]})
    assert newer.json()["pets"][0]["routine"] == routine
    stale = {**owner, "If-Match": saved.headers["ETag"]}
    assert client.put("/api/world", headers=stale, json={"pets": []}).status_code == 412
    client.put("/api/world", headers=owner, json={"pets": []}).raise_for_status()
    restored = client.put("/api/world", headers=owner, json={"pets": [{"pet_id": pet}]})
    assert restored.json()["pets"][0]["routine"] == routine
    for wrong in ({"species": "dog"}, {"rng": -2}, {"seconds": []}):
        body = {"pets": [{**place, "routine": {**routine, **wrong}}]}
        assert client.put("/api/world", headers=owner, json=body).status_code == 422
    assert client.get("/api/world", headers=owner).json()["pets"][0]["routine"] == routine


def create(client, auth):
    p = client.post(
        "/api/pets", headers=auth, json={"name": "Test photo", "species": "cat"}
    )
    assert p.status_code == 201
    pet = p.json()["id"]
    upload = client.post(
        f"/api/pets/{pet}/photos",
        headers=auth,
        files={"file": ("fixture.png", image(), "image/png")},
    )
    assert upload.status_code == 201, upload.text
    return pet, upload.json()


def test_private_pet_portrait_follows_its_source_photo(client):
    owner = signup(client)
    pet, photo = create(client, owner)
    url = f"/api/pets/{pet}/portrait"
    assert client.get(url, headers=signup(client, "another@example.test")).status_code == 404
    response = client.get(url, headers=owner)
    assert response.headers["content-type"] == "image/jpeg"
    with Image.open(io.BytesIO(response.content)) as tile:
        assert tile.size == (192, 192) and not tile.getexif()
    client.delete(f"/api/pets/{pet}/photos/{photo['id']}", headers=owner).raise_for_status()
    assert client.get(url, headers=owner).status_code == 404


def test_first_uploaded_photo_stays_first_with_same_second_timestamp(client, monkeypatch):
    from twin.server import pets

    monkeypatch.setattr(pets, "now", lambda: 1800000000)
    owner = signup(client)
    pet, first = create(client, owner)
    url = f"/api/pets/{pet}"
    portrait = client.get(url + "/portrait", headers=owner).content
    monkeypatch.setattr(pets, "uid", lambda: "0" * 32)
    second = client.post(url + "/photos", headers=owner, files={"file": ("second.png", image(color="#ffffff"))}).json()
    assert second["created_at"] == first["created_at"] and second["id"] < first["id"]
    assert [p["id"] for p in client.get(url + "/photos", headers=owner).json()] == [first["id"], second["id"]]
    assert client.get(url + "/portrait", headers=owner).content == portrait


def assessment():
    return {
        "species": "cat",
        "usable": True,
        "samePet": "yes",
        "unknown": ["tail"],
        "warnings": [],
        "photos": [{"isPhotograph": True, "animalCount": 1}],
        "features": {"primaryCoat": "brown"},
    }


def imported(client, auth, pet, kind, content, **extra):
    res = client.post(
        f"/api/pets/{pet}/imports",
        headers=auth,
        data={"kind": kind, **extra},
        files={"file": ("fixture", content, "application/octet-stream")},
    )
    assert res.status_code == 202, res.text
    return res.json()["id"]


def reviewed(client, auth, job):
    assert worker.run_once()
    response = client.get(f"/api/jobs/{job}", headers=auth)
    assert response.json()["status"] == "AwaitingReview", response.text
    result = client.post(f"/api/jobs/{job}/approve", headers=auth)
    assert result.json()["status"] == "Completed", result.text
    return result.json()["result"]


@pytest.mark.parametrize(
    ("folder", "filename", "name", "species", "localized"),
    [("chelsea", "photo.png", "Chelsea", "cat", "切尔西"),
     ("beagle", "photo.jpg", "Beagle", "dog", "比格犬")],
)
def test_chinese_sample_names_require_matching_photo(client, folder, filename, name, species, localized):
    auth = signup(client)
    created = client.post("/api/pets", headers=auth, json={"name": name, "species": species})
    path = "/api/pets/" + created.json()["id"]
    sample = Path(__file__).resolve().parents[1] / "resources/samples" / folder / filename
    assert "display_name_zh" not in client.get(path + "/manifest", headers=auth).json()
    assert client.post(path + "/photos", headers=auth, files={"file": (filename, sample.read_bytes())}).is_success
    for pet in (client.get("/api/pets", headers=auth).json()[0], client.get(path + "/manifest", headers=auth).json()):
        assert (pet["name"], pet["display_name_zh"]) == (name, localized)
    assert client.patch(path, headers=auth, json={"name": "我的宠物"}).is_success
    assert "display_name_zh" not in client.get(path + "/manifest", headers=auth).json()


def test_release_restore_and_isolation(client):
    owner = signup(client)
    pet, photo = create(client, owner)
    assert (
        client.post(
            "/api/jobs", headers=owner, json={"pet_id": pet, "kind": "master"}
        ).status_code
        == 409
    )
    job = imported(client, owner, pet, "analysis", json.dumps(assessment()).encode())
    reviewed(client, owner, job)
    assert (
        client.get(f"/api/pets/{pet}/profile", headers=owner).json()["features"][
            "primaryCoat"
        ]
        == "brown"
    )
    master = reviewed(client, owner, imported(client, owner, pet, "master", image()))[
        "asset_id"
    ]
    views = reviewed(client, owner, imported(client, owner, pet, "views", image(2, 2)))[
        "asset_id"
    ]
    anim = imported(
        client,
        owner,
        pet,
        "animation",
        image(2, 2),
        action="idle",
        columns=2,
        rows=2,
        frame_count=4,
    )
    assert worker.run_once()
    assert (
        client.get(f"/api/pets/{pet}/manifest", headers=owner).json()["animations"]
        == []
    )
    assert client.get(f"/api/pets/{pet}", headers=owner).json()["habitat_status"] == "needs_standing_clip"
    asset = client.post(f"/api/jobs/{anim}/approve", headers=owner).json()["result"][
        "asset_id"
    ]
    clip = client.get(f"/api/pets/{pet}/manifest", headers=owner).json()["animations"][
        0
    ]
    assert clip["asset_id"] == asset
    assert client.get(f"/api/pets/{pet}", headers=owner).json()["habitat_status"] == "ready"
    assert client.get(clip["metadata_url"], headers=owner).json()["frameCount"] == 4
    atlas = client.get(clip["sheet_url"], headers=owner)
    assert atlas.headers["cache-control"] == "private, no-store"
    assert atlas.content.startswith(b"\x89PNG")
    exported = client.get(f"/api/assets/{asset}/export", headers=owner)
    with zipfile.ZipFile(io.BytesIO(exported.content)) as archive:
        assert {
            "atlas.png",
            "manifest.json",
            "quality.json",
            "generation.json",
            "preview.gif",
        } <= set(archive.namelist())
    # Approving a replacement invalidates the dependent published clips until their
    # parent versions have been explicitly restored.
    reviewed(
        client, owner, imported(client, owner, pet, "master", image(color="#673202"))
    )
    assert (
        client.get(f"/api/pets/{pet}/manifest", headers=owner).json()["animations"]
        == []
    )
    assert (
        client.post(f"/api/assets/{asset}/activate", headers=owner).status_code == 409
    )
    for key in (master, views, asset):
        assert (
            client.post(f"/api/assets/{key}/activate", headers=owner).status_code == 200
        )
    assert (
        client.put(
            "/api/world",
            headers=owner,
            json={"scene": "orchard", "pets": [{"pet_id": pet, "x": 1, "y": 2}]},
        ).status_code
        == 200
    )
    other = signup(client, "separate@example.test")
    assert client.get("/api/pets", headers=other).json() == []
    assert client.get("/api/world", headers=other).json()["pets"] == []
    assert (
        client.put(
            "/api/world", headers=other, json={"pets": [{"pet_id": pet}]}
        ).status_code
        == 404
    )
    for route in (
        f"/api/jobs/{job}",
        f"/api/pets/{pet}",
        photo["url"],
        clip["sheet_url"],
        f"/api/assets/{asset}/export",
    ):
        assert client.get(route, headers=other).status_code == 404
    assert client.delete(f"/api/pets/{pet}", headers=owner).status_code == 200
    for folder in ("photos", "assets", "imports"):
        assert not (base() / folder / pet).exists()
    assert client.get("/api/world", headers=owner).json()["pets"] == []


def test_recovery_cancellation_and_idempotency(client):
    owner = signup(client)
    pet, photo = create(client, owner)
    data = {"pet_id": pet, "kind": "analysis", "idempotency_key": "first"}
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        results = list(
            pool.map(
                lambda _: client.post("/api/jobs", headers=owner, json=data).json()[
                    "id"
                ],
                range(4),
            )
        )
    assert len(set(results)) == 1
    job = worker.claim()
    with connection(True) as db:
        db.execute("UPDATE jobs SET expires=? WHERE id=?", (now() - 1, job["id"]))
    next_job = worker.claim()
    assert next_job["attempt"] == 2 and next_job["lease"] != job["lease"]
    with pytest.raises(worker.LeaseLost):
        worker.stage(job, "Generating")
    assert (
        client.post(f"/api/jobs/{job['id']}/cancel", headers=owner).json()["status"]
        == "Cancelled"
    )
    with pytest.raises(worker.LeaseLost):
        worker.publish(next_job, assessment(), None, None, None)
    assert (
        client.get(f"/api/jobs/{job['id']}", headers=owner).json()["attempts"][-1][
            "outcome"
        ]
        == "Cancelled"
    )
    retry = client.post(f"/api/jobs/{job['id']}/retry", headers=owner)
    assert retry.status_code == 202 and retry.json()["id"] != job["id"]
    assert (
        client.delete(
            f"/api/pets/{pet}/photos/{photo['id']}", headers=owner
        ).status_code
        == 200
    )
    assert worker.run_once()
    assert (
        client.get("/api/jobs/" + retry.json()["id"], headers=owner).json()["status"]
        == "Failed"
    )


def test_cookie_security_image_validation_and_current_review(client):
    owner = signup(client)
    pet, photo = create(client, owner)
    assert (
        client.post(
            "/api/pets",
            headers={"Origin": "https://outside.example"},
            json={"name": "Other", "species": "dog"},
        ).status_code
        == 403
    )
    assert (
        client.post(
            f"/api/pets/{pet}/photos",
            headers=owner,
            files={"file": ("bogus.jpg", b"plain text")},
        ).status_code
        == 422
    )
    job = imported(client, owner, pet, "analysis", json.dumps(assessment()).encode())
    assert worker.run_once()
    assert (
        client.post(
            f"/api/pets/{pet}/photos",
            headers=owner,
            files={"file": ("second.png", image(color="#bbccdd"))},
        ).status_code
        == 201
    )
    assert client.post(f"/api/jobs/{job}/approve", headers=owner).status_code == 409
    assert (
        client.post(
            "/api/me/password",
            headers=owner,
            json={
                "current_password": "integration-passphrase",
                "new_password": "new-test-password",
            },
        ).status_code
        == 200
    )
    assert client.get("/api/me", headers=owner).status_code == 401
    assert (
        client.post(
            "/api/auth/login",
            json={"email": "owner@example.test", "password": "new-test-password"},
        ).status_code
        == 200
    )
    assert client.post("/api/auth/logout").status_code == 200
    assert client.get("/api/me").status_code == 401


def test_scoped_frame_repair_and_metering(client, monkeypatch):
    monkeypatch.setenv("TWIN_REQUEST_COST_USD", '{"repair":"0.05"}')
    owner = signup(client)
    pet, _ = create(client, owner)
    for kind, content in (
        ("analysis", json.dumps(assessment()).encode()),
        ("master", image()),
        ("views", image(2, 2)),
    ):
        reviewed(client, owner, imported(client, owner, pet, kind, content))
    first = reviewed(
        client,
        owner,
        imported(
            client,
            owner,
            pet,
            "animation",
            image(2, 2),
            action="idle",
            columns=2,
            rows=2,
            frame_count=4,
        ),
    )["asset_id"]
    reviewed(
        client,
        owner,
        imported(client, owner, pet, "animation", image(4, 2), action="walk"),
    )
    job = client.post(
        "/api/jobs",
        headers=owner,
        json={
            "pet_id": pet,
            "kind": "animation",
            "action": "idle",
            "repair_index": 1,
            "issue": "Change only the test fixture frame",
        },
    ).json()
    original_job = job["id"]
    assert (
        client.post(f"/api/jobs/{original_job}/cancel", headers=owner).status_code
        == 200
    )
    job = client.post(f"/api/jobs/{original_job}/retry", headers=owner).json()

    class FixtureProvider:
        def generate(
            self, kind, photos, species, features, master, references, **params
        ):
            assert (
                kind == "repair"
                and params["repair_index"] == 1
                and "pose_reference" not in params
                and params["repair_sheet"].is_file()
            )
            return image(color="#543210"), {
                "model": "test-double",
                "usage": {"output_tokens": 4},
            }

    assert worker.run_once(FixtureProvider())
    current = client.get("/api/jobs/" + job["id"], headers=owner).json()
    assert current["status"] == "AwaitingReview", current
    usage = current["attempts"][0]["metering"]
    assert usage["estimatedUSD"] == "0.05" and usage["providerUsage"] == {
        "output_tokens": 4
    }
    new = client.post("/api/jobs/" + job["id"] + "/approve", headers=owner).json()[
        "result"
    ]["asset_id"]
    assert (
        client.post(f"/api/jobs/{original_job}/retry", headers=owner).status_code == 409
    )
    for i in range(4):
        old_png = client.get(
            f"/api/assets/{first}/files/frames/{i:03}.png", headers=owner
        ).content
        new_png = client.get(
            f"/api/assets/{new}/files/frames/{i:03}.png", headers=owner
        ).content
        assert (old_png != new_png) == (i == 1)


def test_job_limits_priority_and_transient_attempt(client, monkeypatch):
    monkeypatch.setenv("TWIN_USER_CONCURRENCY", "1")
    monkeypatch.setenv("TWIN_DAILY_JOBS", "2")
    owner = signup(client)
    pet, _ = create(client, owner)
    basic = {"pet_id": pet, "kind": "analysis"}
    pending = client.post(
        "/api/jobs", headers=owner, json={**basic, "idempotency_key": "one"}
    ).json()
    urgent = client.post(
        "/api/jobs", headers=owner, json={**basic, "force": True, "priority": 1}
    ).json()
    assert (
        client.post(
            "/api/jobs", headers=owner, json={**basic, "force": True}
        ).status_code
        == 429
    )
    held = worker.claim()
    assert held["id"] == urgent["id"] and worker.claim() is None
    assert (
        client.post("/api/jobs/" + urgent["id"] + "/cancel", headers=owner).status_code
        == 200
    )

    class OnceUnavailable:
        def analyze(self, photos, species):
            raise httpx.ReadTimeout("fixture provider timed out")

    assert worker.run_once(OnceUnavailable())
    result = client.get("/api/jobs/" + pending["id"], headers=owner).json()
    assert result["status"] == "Pending" and result["attempt"] == 1
    with connection(True) as db:
        db.execute("UPDATE jobs SET available=? WHERE id=?", (now(), pending["id"]))

    class Available:
        def analyze(self, photos, species):
            return assessment()

    assert worker.run_once(Available())
    result = client.get("/api/jobs/" + pending["id"], headers=owner).json()
    assert result["status"] == "AwaitingReview" and result["attempt"] == 2
