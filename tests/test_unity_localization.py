"""The shipped Chinese action names stay in sync with the versioned action catalog."""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def test_unity_action_labels_match_the_catalog():
    catalog = json.loads((ROOT / "resources/actions/v2.json").read_bytes())["actions"]
    unity_labels = ROOT / "apps/unity/Assets/Resources/HabitatActionLabels.json"
    entries = json.loads(unity_labels.read_bytes())["actions"]
    published = {entry["id"]: entry["label"] for entry in entries}
    assert len(entries) == len(published), (
        "The player label file contains duplicate action IDs"
    )
    assert published == {
        action_id: action["label"] for action_id, action in catalog.items()
    }
    assert all(
        any("\u4e00" <= ch <= "\u9fff" for ch in label) for label in published.values()
    )
