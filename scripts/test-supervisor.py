"""Exercise local release activation and recovery without installing a service or launching ARK."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import signal
import socket
import subprocess
import tempfile
import time
from urllib.request import HTTPCookieProcessor, Request, build_opener
from urllib.parse import urlencode
import re


def wait_for(probe, limit=65):
    deadline = time.monotonic() + limit
    last_error = None
    while time.monotonic() < deadline:
        try:
            if result := probe():
                return result
        except (OSError, ValueError) as exc:
            last_error = exc
        time.sleep(.4)
    raise AssertionError(f"Panel did not become ready: {last_error}")


def run(supervisor, previous, replacement, old_version, new_version):
    suffix = ".exe" if os.name == "nt" else ""
    with tempfile.TemporaryDirectory(prefix="ark-supervision-") as temp:
        root = Path(temp)
        releases, data = root / "releases", root / "data"
        releases.mkdir()
        data.mkdir()
        shutil.copytree(previous, releases / "active")
        password = "Disposable supervisor fixture password"
        (data / "bootstrap-password").write_text(password, encoding="utf-8")
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        url = f"http://127.0.0.1:{port}"
        http = build_opener(HTTPCookieProcessor())

        def get_json(path):
            with http.open(url + path, timeout=3) as response:
                return json.load(response)

        def health(version):
            return get_json("/health")["version"] == version

        def post(path, body, headers):
            return http.open(Request(url + path, data=body, headers=headers), timeout=5)

        def request(phase, version):
            file = releases / "request.tmp"
            file.write_text(json.dumps({"phase": phase, "version": version, "at": "2026-01-01T00:00:00Z"}), encoding="utf-8")
            file.replace(releases / "update-request.json")
            # Restart only the fixture supervisor. This models the installer handoff.
            # The browser path asks its web child to exit and the same supervisor consumes the request.

        def staged(version, broken=False):
            staging = releases / "active.staged"
            shutil.copytree(replacement, staging)
            (staging / ".ark-update-version").write_text(version, encoding="utf-8")
            if broken:
                (staging / ("ArkManager.Web" + suffix)).unlink()

        def state(phase):
            with (releases / "update-status.json").open(encoding="utf-8") as stream:
                return json.load(stream)["phase"] == phase

        def stop(process):
            if process.poll() is not None:
                return
            if os.name == "nt":
                subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], check=False, capture_output=True)
            else:
                process.send_signal(signal.SIGTERM)
            process.wait(timeout=15)

        with (root / "fixture.log").open("w+", encoding="utf-8") as log:
            def start():
                return subprocess.Popen([str(supervisor), str(releases), str(data), str(port)], stdout=log, stderr=log)

            process = start()
            try:
                wait_for(lambda: health(old_version))
                with http.open(url + "/login", timeout=5) as response:
                    login = response.read().decode()
                token = re.search(r'name="__RequestVerificationToken" value="([^"]+)"', login).group(1)
                with post("/session/login", urlencode({"password": password, "__RequestVerificationToken": token}).encode(),
                          {"Content-Type": "application/x-www-form-urlencoded"}):
                    pass
                csrf = get_json("/api/token")["token"]
                with post("/api/profiles", b'{"name":"Persistent fixture"}',
                          {"Content-Type": "application/json", "RequestVerificationToken": csrf}):
                    pass
                saved = lambda: hashlib.sha256((data / "profiles.json").read_bytes()).digest()
                baseline = saved()

                staged(new_version)
                request("Upgrade", new_version)
                stop(process)
                process = start()
                wait_for(lambda: health(new_version) and state("Completed"))
                assert saved() == baseline and get_json("/api/profiles")[0]["name"] == "Persistent fixture"

                request("Rollback", "previous")
                stop(process)
                process = start()
                wait_for(lambda: health(old_version) and state("Rolled back"))

                staged(new_version, broken=True)
                request("Upgrade", new_version)
                stop(process)
                process = start()
                wait_for(lambda: health(old_version) and state("Rolled back") and
                         len(get_json("/api/manager-update")["history"]) >= 3)
                assert saved() == baseline
                history = get_json("/api/manager-update")["history"]
                assert len(history) >= 3 and history[0]["phase"] == "Rolled back"
                print("Verified activation, rollback, failed-candidate recovery, persisted profile and authenticated session.")
            except Exception:
                log.seek(0)
                print(log.read())
                raise
            finally:
                stop(process)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("supervisor", type=lambda path: Path(path).resolve())
    parser.add_argument("previous", type=lambda path: Path(path).resolve())
    parser.add_argument("replacement", type=lambda path: Path(path).resolve())
    parser.add_argument("old_version")
    parser.add_argument("new_version")
    run(**vars(parser.parse_args()))
