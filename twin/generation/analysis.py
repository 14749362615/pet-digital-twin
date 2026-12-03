"""Schema for photograph-derived evidence. Null is an explicit unknown."""

FEATURES = (
    "possibleBreed",
    "primaryCoat",
    "secondaryCoat",
    "hairLength",
    "hairTexture",
    "markingShape",
    "leftMarkings",
    "rightMarkings",
    "face",
    "eyeColor",
    "noseColor",
    "earShape",
    "earSize",
    "tailShape",
    "tailLength",
    "proportions",
    "limbs",
    "identifyingMarks",
    "accessories",
    "asymmetry",
)


def record(fields):
    return {
        "type": "object",
        "properties": fields,
        "additionalProperties": False,
        "required": list(fields),
    }


STR = {"type": "string"}
STRINGS = {"type": "array", "items": STR}
SCHEMA = record(
    {
        "species": {"type": "string", "enum": ["cat", "dog", "unsupported", "unknown"]},
        "usable": {"type": "boolean"},
        "samePet": {"type": "string", "enum": ["yes", "no", "unknown"]},
        "features": record({key: {"type": ["string", "null"]} for key in FEATURES}),
        "unknown": STRINGS,
        "warnings": STRINGS,
        "photos": {
            "type": "array",
            "items": record(
                {
                    "photoIndex": {"type": "integer"},
                    "quality": STR,
                    "lighting": STR,
                    "focus": STR,
                    "occlusion": STR,
                    "completeness": STR,
                    "isPhotograph": {"type": "boolean"},
                    "animalCount": {"type": "integer"},
                }
            ),
        },
    }
)


def validate_analysis(result, species, count):
    try:
        features = result["features"]
        photos = result["photos"]
        if (
            not isinstance(features, dict)
            or len(photos) != count
            or type(result["usable"]) is not bool
            or result["samePet"] not in ("yes", "no", "unknown")
            or not isinstance(result["warnings"], list)
            or not isinstance(result["unknown"], list)
            or any(key not in features for key in FEATURES)
        ):
            raise ValueError
        unusable = (
            result["species"] != species
            or result["samePet"] == "no"
            or any(
                p["isPhotograph"] is not True or p["animalCount"] != 1 for p in photos
            )
        )
        if count == 1:
            result["samePet"] = "unknown"
        result["features"] = {
            key: features[key] for key in FEATURES if features[key] is not None
        }
        if unusable:
            result["usable"] = False
            result["warnings"].append(
                "A clear photograph of the same single pet is required."
            )
        return result
    except (KeyError, TypeError, ValueError) as exc:
        raise ValueError("Incomplete photograph analysis returned by provider") from exc
