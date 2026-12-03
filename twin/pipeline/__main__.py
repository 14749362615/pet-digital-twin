"""Import real sprite sheets, GIFs or a folder of numbered frames."""

import argparse
from pathlib import Path

from . import process_animation


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--pet-id", required=True)
    parser.add_argument("--species", required=True, choices=("cat", "dog"))
    parser.add_argument("--action", required=True)
    parser.add_argument("--direction", default="right")
    parser.add_argument("--version", type=int, default=1)
    parser.add_argument("--reference", type=Path)
    parser.add_argument("--columns", type=int)
    parser.add_argument("--rows", type=int)
    parser.add_argument("--frame-count", type=int)
    args = vars(parser.parse_args())
    manifest = process_animation(**args)
    print(f"Published {manifest['frameCount']} frames to {args['output']}")


if __name__ == "__main__":
    main()
