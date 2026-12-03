import json
from typing import Literal

from fastapi import APIRouter, HTTPException, Request, Response
from pydantic import Field, JsonValue, field_validator

from .accounts import Input, User
from .store import connection, digest, dump, pet_for

router = APIRouter(prefix="/api")
Direction = Literal["left", "right", "front", "back"]


class Placement(Input):
    pet_id: str
    x: float = Field(default=0, ge=-1000, le=1000, allow_inf_nan=False)
    y: float = Field(default=0, ge=-1000, le=1000, allow_inf_nan=False)
    direction: Direction = "right"
    routine: dict[str, JsonValue] | None = None

    @field_validator("routine")
    @classmethod
    def validate_snapshot(cls, value):
        # Unity JsonUtility may materialize a null inline class as an empty DTO.
        if value is None or not value or (value.get("version") == 0 and not value.get("rng")):
            return None
        if value.get("version") != 1 or len(dump(value).encode()) > 8192:
            raise ValueError("Unsupported or oversized routine snapshot")
        if value.get("species") not in ("cat", "dog"):
            raise ValueError("Routine snapshot requires a supported species")
        rng = value.get("rng")
        if type(rng) is not int or not 1 <= rng <= 0xFFFFFFFF:
            raise ValueError("Invalid routine random state")
        for key, size in (("seconds", 13), ("lastEndedUtc", 13), ("recent", 4)):
            if not isinstance(value.get(key), list) or len(value[key]) != size:
                raise ValueError(f"Invalid routine history: {key}")
        return value


class World(Input):
    scene: Literal["home", "meadow", "orchard"] = "home"
    pets: list[Placement] = Field(max_length=100)


def read_world(db, user):
    world = dict(
        db.execute("SELECT id,scene FROM worlds WHERE user_id=?", (user,)).fetchone()
    )
    pets = []
    for row in db.execute(
        "SELECT w.*, r.snapshot FROM world_pets w JOIN pets p ON p.id=w.pet_id "
        "LEFT JOIN pet_routines r ON r.pet_id=w.pet_id WHERE p.user_id=? ORDER BY w.pet_id",
        (user,),
    ):
        placement = dict(row)
        snapshot = placement.pop("snapshot")
        if snapshot is not None:
            placement["routine"] = json.loads(snapshot)
        pets.append(placement)
    return {**world, "name": "My world", "pets": pets}


@router.get("/world")
def world(user: User, response: Response):
    with connection() as db:
        result = read_world(db, user)
        response.headers["ETag"] = '"' + digest(result) + '"'
        return result


@router.put("/world")
def save_world(data: World, user: User, request: Request, response: Response):
    if len({p.pet_id for p in data.pets}) != len(data.pets):
        raise HTTPException(422, "A pet may appear only once per world")
    with connection(True) as db:
        expected = request.headers.get("If-Match")
        if expected and expected != '"' + digest(read_world(db, user)) + '"':
            raise HTTPException(412, "World changed. Reload the latest placements.")
        for p in data.pets:
            pet = pet_for(db, user, p.pet_id)
            if p.routine is not None:
                if p.routine["species"] != pet["species"]:
                    raise HTTPException(422, "Routine species differs from pet")
                db.execute(
                    "INSERT INTO pet_routines(pet_id,snapshot) VALUES(?,?) "
                    "ON CONFLICT(pet_id) DO UPDATE SET snapshot=excluded.snapshot",
                    (p.pet_id, dump(p.routine)),
                )
        db.execute("UPDATE worlds SET scene=? WHERE user_id=?", (data.scene, user))
        db.execute(
            "DELETE FROM world_pets WHERE pet_id IN (SELECT id FROM pets WHERE user_id=?)",
            (user,),
        )
        db.executemany(
            "INSERT INTO world_pets VALUES(?,?,?,?)",
            [(p.pet_id, p.x, p.y, p.direction) for p in data.pets],
        )
        result = read_world(db, user)
        response.headers["ETag"] = '"' + digest(result) + '"'
        return result
