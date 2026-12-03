"""Load immutable style, action and prompt releases from the project resources."""

import json
import os
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "resources"


def load_release(collection: str, version: str) -> dict:
    if not re.fullmatch(r"v[0-9]+", version):
        raise ValueError("Invalid resource version")
    path = ROOT / collection / f"{version}.json"
    return json.loads(path.read_text(encoding="utf-8"))


STYLE = load_release("art-style", os.getenv("TWIN_STYLE_VERSION", "v1"))
ACTION_RELEASE = load_release("actions", os.getenv("TWIN_ACTION_VERSION", "v2"))
ACTIONS = ACTION_RELEASE["actions"]
DIRECTIONS = ("front", "back", "left", "right")


def action_spec(species: str, action: str) -> dict:
    if species not in ACTION_RELEASE["anatomy"]:
        raise ValueError("Unsupported pet species")
    spec = ACTIONS.get(action)
    if spec is None or spec["species"] not in ("both", species):
        raise ValueError(f"Unknown action for {species}: {action}")
    allowed = [
        key
        for key, target in ACTIONS.items()
        if target["startPose"] == spec["endPose"]
        and target["species"] in ("both", species)
    ]
    return {**spec, "actionId": action, "allowedNext": allowed}


class PromptBook:
    def __init__(self, version=None, language=None):
        language = language or os.getenv("TWIN_PROMPT_LANGUAGE", "en")
        if language not in ("en", "zh"):
            raise ValueError("Prompt language must be en or zh")
        self.version = version or os.getenv("TWIN_PROMPT_VERSION", "v1")
        self.language = language
        self.templates = load_release("prompts", self.version)

    def render(self, name, **values):
        return self.templates[name][self.language].format_map(values)

    def compose(
        self, kind, species, profile, action, direction, repair=None, issue=None
    ):
        if kind not in ("master", "references", "animation", "repair"):
            raise ValueError("Unsupported generation kind")
        spec = action_spec(species, action)
        if direction not in DIRECTIONS:
            raise ValueError("Invalid direction")
        # Provider records can include a complete earlier prompt. Exclude audit data
        # from future prompts and retain the original observed attributes.
        observed = {k: v for k, v in profile.items() if k != "generation"}
        args = dict(spec, action=action, species=species, direction=direction)
        args.update(
            description=spec["description"][self.language],
            mechanics=ACTION_RELEASE["anatomy"][species][self.language],
        )
        parts = [
            STYLE["prompt"][self.language],
            self.render("identity", profile=json.dumps(observed, ensure_ascii=False)),
        ]
        if kind != "repair":
            parts.append(self.render(kind, **args))
        else:
            parts.extend((spec["description"][self.language], args["mechanics"]))
        if kind == "animation":
            template = "once" if spec["loopMode"] == "finite" else spec["loopMode"]
            parts.append(self.render(template))
        if repair is not None:
            parts.append(self.render("repair", index=repair, issue=issue or ""))
        elif issue:
            parts.append(self.render("regenerate", issue=issue))
        return "\n\n".join(parts)
