"""Chinese display names for the two photographed examples shipped with the studio."""

import json
from pathlib import Path


_catalog = Path(__file__).resolve().parents[2] / "resources/samples/catalog.json"
_samples = {
    (sample["name"], sample["species"]): sample
    for sample in json.loads(_catalog.read_text(encoding="utf-8")).values()
}


def sample_label(db, pet):
    sample = _samples.get((pet["name"], pet["species"]))
    if sample is None:
        return {}
    # Match the same single source photograph used by the example importer.
    # A personal pet with the same name keeps its owner's spelling.
    photos = db.execute(
        "SELECT sha256 FROM photos WHERE pet_id=? LIMIT 2", (pet["id"],)
    ).fetchall()
    if len(photos) == 1 and photos[0]["sha256"] == sample["photo_sha256"]:
        return {"display_name_zh": sample["name_zh"]}
    return {}
