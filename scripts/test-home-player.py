"""Observe both household chains in a real Windows player using an isolated local account."""
import os
import secrets
import socket
import subprocess
import sys
import tempfile
import time
from contextlib import ExitStack
from datetime import datetime
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[1]
PLAYER = ROOT / "apps/unity/Builds/Review/PetHabitat.exe"


def stop(child):
    if child.poll() is None:
        child.terminate()
        child.wait(timeout=10)


def incoming(species, now, offset):
    return {
        "version": 1, "species": species, "rng": 17239213,
        "offsetMinutes": offset, "current": "", "pending": "eat" if species == "cat" else "door_wait",
        "targetId": "", "startedUtc": 0, "endsUtc": 0, "simulatedUtc": now,
        "day": (now + offset * 60) // 86400, "awakeSeconds": 3600,
        "lastMealUtc": now - 10800, "lastDrinkUtc": now - 1200,
        "exertion": 0, "todayTransitionSeconds": 0, "seconds": [0] * 13,
        "lastEndedUtc": [0] * 13, "recent": [""] * 4,
    }


def main():
    if not PLAYER.is_file():
        raise SystemExit("Build the review player with apps/unity/scripts/editor.ps1 -Task review")
    output = ROOT / "apps/unity/Logs" / ("home-review-" + datetime.now().strftime("%Y%m%d-%H%M%S"))
    output.mkdir(parents=True)
    with ExitStack() as stack:
        data = stack.enter_context(tempfile.TemporaryDirectory(prefix="habitat-review-"))
        with socket.socket() as port:
            port.bind(("127.0.0.1", 0))
            number = port.getsockname()[1]
        origin = f"http://127.0.0.1:{number}"
        email = "native-review@example.test"
        password = secrets.token_urlsafe(24)
        env = {**os.environ, "TWIN_DATA_DIR": data, "TWIN_SERVER_URL": origin,
               "TWIN_REVIEW_OUTPUT": str(output), "TWIN_SAMPLE_EMAIL": email, "TWIN_SAMPLE_PASSWORD": password,
               "TWIN_ACTION_VERSION": "v2", "PYTHONPATH": str(ROOT)}
        for name, args in [
            ("api", ["uvicorn", "twin.server.app:app", "--port", str(number)]),
            ("worker", ["twin.server.worker"]),
        ]:
            log = stack.enter_context((output / (name + ".log")).open("wb"))
            process = subprocess.Popen([sys.executable, "-m", *args], cwd=ROOT, env=env, stdout=log, stderr=log)
            stack.callback(stop, process)
        with httpx.Client(base_url=origin + "/api/", timeout=15) as client:
            for _ in range(80):
                try:
                    if client.get("health").is_success:
                        break
                except httpx.TransportError:
                    pass
                time.sleep(.25)
            client.post("auth/register", json={"email": email, "password": password}).raise_for_status()
            subprocess.run([sys.executable, "scripts/sample.py", "--origin", origin], cwd=ROOT, env=env, check=True)
            species = {p["id"]: p["species"] for p in client.get("pets").json()}
            for fps in (30, 120):
                result = client.get("world")
                placements = result.json()["pets"]
                now = int(time.time())
                offset = int(datetime.now().astimezone().utcoffset().total_seconds() // 60)
                for pet in placements:
                    kind = species[pet["pet_id"]]
                    pet.update(x=-1.25 if kind == "cat" else -6.75, y=-1.75,
                               routine=incoming(kind, now, offset))
                client.put("world", headers={"If-Match": result.headers["etag"]},
                           json={"scene": "home", "pets": placements}).raise_for_status()
                take = output / str(fps)
                take.mkdir()
                logfile = take / "player.log"
                review_env = {**env, "TWIN_REVIEW_OUTPUT": str(take), "TWIN_REVIEW_FPS": str(fps)}
                subprocess.run([str(PLAYER), "-local-sample", "-logFile", str(logfile),
                                "-screen-width", "1366", "-screen-height", "768", "-screen-fullscreen", "0"],
                               env=review_env, cwd=PLAYER.parent, check=True, timeout=210)
                log = logfile.read_text(encoding="utf-8", errors="replace")
                for marker in ("HOME_NATIVE_CHAINS_OK", "HOME_NATIVE_FACE_WASH_OK", f"HOME_NATIVE_TARGET_FPS {fps}"):
                    if marker not in log:
                        raise RuntimeError(f"Missing {marker} in {logfile}")
                if len(list(take.glob("*.png"))) < 9:
                    raise RuntimeError(f"Missing native screenshots in {take}")
                print(f"Native house chains passed at {fps} FPS: {take}", flush=True)


if __name__ == "__main__":
    main()
