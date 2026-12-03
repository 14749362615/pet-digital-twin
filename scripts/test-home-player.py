"""Verify pet framing, saved routines and household action chains in a native Windows player."""
import argparse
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


def seed_world(client, species, scenario):
    result = client.get("world")
    placements = result.json()["pets"]
    now = int(time.time())
    offset = int(datetime.now().astimezone().utcoffset().total_seconds() // 60)
    for pet in placements:
        kind = species[pet["pet_id"]]
        routine = incoming(kind, now, offset)
        if scenario == "chain":
            x, y = (-1.25 if kind == "cat" else -6.75), -1.75
        else:
            if scenario == "far":
                activity, target, x, y = (("litter", "home.litter.tray", 6.75, -.75) if kind == "cat"
                                           else ("door_wait", "home.entry.mat", -8.75, -.75))
            elif scenario == "outside" and kind == "dog":
                activity, target, x, y = "outing", "home.entry.mat", -8.75, -.75
            elif scenario == "standing":
                # Measure both approved standing sprites side by side on the same clear floorboard.
                activity, target, x, y = "groom", "", (-4.25 if kind == "cat" else -1.75), -2.25
            elif scenario == "preview":
                # Start the disposable demo on one floor level, then let each animal continue its routine.
                activity, target, x, y = (("groom", "", -4.25, -2.25) if kind == "cat"
                                           else ("explore", "", -1.75, -2.25))
            else:
                activity, target, x, y = (("sleep", "home.bed.quilt", -6.75, -.75) if kind == "cat"
                                           else ("sleep", "home.bed.daybed", -5.75, -2.75))
            remaining = (75 if kind == "cat" else 60) if scenario == "preview" else 1200
            routine.update(current=activity, targetId=target, pending="", startedUtc=now-120, endsUtc=now+remaining)
        pet.update(x=x, y=y, routine=routine)
    client.put("world", headers={"If-Match": result.headers["etag"]},
               json={"scene": "home", "pets": placements}).raise_for_status()


def saved_activities(client):
    return {p["pet_id"]: tuple(p["routine"][key] for key in ("current", "rng", "startedUtc", "endsUtc"))
            for p in client.get("world").json()["pets"]}


def run_player(env, take, width, height, fps, scenario):
    take.mkdir(parents=True)
    logfile = take / "player.log"
    review_env = {**env, "TWIN_REVIEW_OUTPUT": str(take), "TWIN_REVIEW_FPS": str(fps),
                  "TWIN_REVIEW_FOLLOW": "cat" if width == 1080 else "dog",
                  "TWIN_REVIEW_FOCUS": "" if scenario == "chain" else scenario}
    subprocess.run([str(PLAYER), "-local-sample", "-logFile", str(logfile),
                    "-screen-width", str(width), "-screen-height", str(height), "-screen-fullscreen", "0"],
                   env=review_env, cwd=PLAYER.parent, check=True, timeout=210)
    log = logfile.read_text(encoding="utf-8", errors="replace")
    markers = (("HOME_NATIVE_CHAINS_OK", "HOME_NATIVE_FACE_WASH_OK", f"HOME_NATIVE_TARGET_FPS {fps}")
               if scenario == "chain" else (f"HOME_FOCUS_OK {scenario} {width}x{height}",))
    if any(marker not in log for marker in markers) or len(list(take.glob("*.png"))) < (9 if scenario == "chain" else 1):
        raise RuntimeError(f"Incomplete native verification: {logfile}")
    print(f"{width}x{height} {scenario} passed: {take}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--open-client", action="store_true",
                        help="Open the release player with the two public samples. Close its window to end the local session.")
    open_client = parser.parse_args().open_client
    release = ROOT / "apps/unity/Builds/Windows/PetHabitat.exe"
    if open_client and not release.is_file():
        raise SystemExit("Build the Windows player with apps/unity/scripts/editor.ps1 -Task build")
    if not open_client and not PLAYER.is_file():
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
            if open_client:
                seed_world(client, species, "preview")
                logfile = output / "release-preview.log"
                with subprocess.Popen([str(release), "-local-sample", "-screen-width", "1366",
                                       "-screen-height", "768", "-screen-fullscreen", "0", "-logFile", str(logfile)],
                                      env=env, cwd=release.parent) as player:
                    print(f"Opened release preview, PID {player.pid}. Close the window to end the local session.", flush=True)
                    player.wait()
                return
            for width, height, fps in ((1080, 720, 30), (1366, 768, 120)):
                for scenario in ("sleep", "reopen", "standing", "far", "outside", "chain"):
                    if scenario != "reopen":
                        seed_world(client, species, scenario)
                    if scenario in ("sleep", "reopen"):
                        before = saved_activities(client)
                    run_player(env, output / f"{width}x{height}" / scenario, width, height, fps, scenario)
                    if scenario in ("sleep", "reopen") and saved_activities(client) != before:
                        raise RuntimeError("Closing or reopening the player reset a sleep interval")
            print("All native pet focus and household checks passed.", flush=True)


if __name__ == "__main__":
    main()
