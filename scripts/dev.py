"""Start the web studio and worker together, and close both on exit."""
import argparse
import os
import signal
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def launch_module(arguments, environment=None):
    env = dict(os.environ if environment is None else environment)
    executable = sys.executable
    if os.name == "nt" and sys.base_prefix != sys.prefix:
        # Use CPython's multiprocessing approach to keep the real server process
        # as the supervised child instead of the Windows venv redirector.
        env["__PYVENV_LAUNCHER__"] = executable
        executable = sys._base_executable
    return subprocess.Popen([executable, "-m", *arguments], cwd=ROOT, env=env)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=int(os.getenv("TWIN_PORT", "8000")))
    parser.add_argument("--host", default=os.getenv("TWIN_BIND_HOST", "127.0.0.1"))
    args = parser.parse_args()
    services = [
        ["uvicorn", "twin.server.app:app", "--host", args.host, "--port", str(args.port)],
        ["twin.server.worker"],
    ]
    children = []

    def stop(_signum, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, stop)
    try:
        for command in services:
            children.append(launch_module(command))
        print(f"Studio http://{args.host}:{args.port}/", flush=True)
        while all(child.poll() is None for child in children):
            time.sleep(0.4)
        raise SystemExit(next(child.returncode for child in children if child.returncode is not None))
    except KeyboardInterrupt:
        pass
    finally:
        for child in children:
            if child.poll() is None:
                child.terminate()
        for child in children:
            try:
                child.wait(timeout=8)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()


if __name__ == "__main__":
    main()

