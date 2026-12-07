"""Package the redistributable source, public examples and Windows player."""
import argparse
import hashlib
import os
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
FILES = (
    ".gitignore", ".dockerignore", ".env.example", ".python-version", "pyproject.toml",
    "uv.lock", "Dockerfile", "compose.yaml", "README.md", "CHANGELOG.md",
    "LICENSE", "THIRD_PARTY_NOTICES.md",
)
DIRECTORIES = (
    "apps/web", "apps/unity/Assets", "apps/unity/ProjectSettings", "apps/unity/Packages",
    "apps/unity/Verification", "apps/unity/scripts", "docs", "resources", "scripts", "tests", "twin",
)


def release(output):
    player = ROOT / "apps/web/downloads/PetHabitat-Windows.zip"
    if not player.is_file():
        raise FileNotFoundError("Run scripts/package-client.ps1 before creating the release")
    output.parent.mkdir(parents=True, exist_ok=True)
    paths = [ROOT / name for name in FILES]
    for folder in DIRECTORIES:
        paths.extend(path for path in sorted((ROOT / folder).rglob("*")) if path.is_file()
                     and "__pycache__" not in path.parts and path.suffix != ".pyc")
    with tempfile.TemporaryDirectory(dir=output.parent) as stage:
        artifact = Path(stage) / "release.zip"
        with zipfile.ZipFile(artifact, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
            for path in paths:
                if path.is_symlink():
                    raise ValueError(f"Unexpected symlink in release: {path}")
                z.write(path, "animal-digital-twin/" + path.relative_to(ROOT).as_posix())
        with zipfile.ZipFile(artifact) as z:
            if failed := z.testzip():
                raise IOError("Invalid release member: " + failed)
        os.replace(artifact, output)
    with output.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    print(f"{digest}  {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "dist/animal-digital-twin-0.1.0.zip")
    release(parser.parse_args().output)

