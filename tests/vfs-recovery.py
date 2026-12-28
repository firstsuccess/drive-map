"""Exercise rclone's upload queue and crash recovery without a WinFsp driver."""
import base64
import json
import os
from pathlib import Path
import re
import secrets
import socket
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError
from urllib.request import Request, build_opener, ProxyHandler


engine = Path(sys.argv[1]).resolve()
http = build_opener(ProxyHandler({}))


def port_for_sftp():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def run():
    root = Path(tempfile.gettempdir()) / ("monja-recovery-" + secrets.token_hex(8))
    root.mkdir()
    print(f"Test data: {root}")
    remote = root / "remote"
    remote.mkdir()
    source = root / "テスト 临时.txt"
    content = "pending upload recovery".encode()
    source.write_bytes(content)
    password = secrets.token_hex(20)
    auth = "Basic " + base64.b64encode(f"probe:{password}".encode()).decode()
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("RCLONE_")}
    env.update(RCLONE_RC_USER="probe", RCLONE_RC_PASS=password, RCLONE_USER="probe", RCLONE_PASS=password)
    sftp = port_for_sftp()
    config = ["--config", str(root / "rclone.conf")]
    encoded_password = subprocess.check_output(
        [engine, "obscure", "-"], input=password.encode(), env=env).decode().strip()
    env.update(RCLONE_CONFIG_TEST_TYPE="sftp", RCLONE_CONFIG_TEST_HOST="127.0.0.1",
               RCLONE_CONFIG_TEST_USER="probe", RCLONE_CONFIG_TEST_PORT=str(sftp),
               RCLONE_CONFIG_TEST_PASS=encoded_password, RCLONE_CONFIG_TEST_DISABLE_HASHCHECK="true")

    def call(port, command, data=None, authorized=True):
        headers = {"Content-Type": "application/json"}
        if authorized:
            headers["Authorization"] = auth
        request = Request(f"http://127.0.0.1:{port}/{command}",
                          json.dumps(data or {}).encode(), headers)
        with http.open(request, timeout=5) as response:
            return json.load(response)

    def start(delay, log_path):
        with log_path.open("wb") as log:
            process = subprocess.Popen([engine, *config, "serve", "sftp", str(remote),
                "--addr", f"127.0.0.1:{sftp}", "--rc", "--rc-addr", "127.0.0.1:0",
                "--cache-dir", str(root / "cache"), "--vfs-cache-mode", "full",
                "--vfs-write-back", delay, "--log-level", "INFO"], env=env, stderr=log)
        try:
            for _ in range(100):
                log = log_path.read_text(errors="replace")
                address = re.search(r"Serving remote control on http://127\.0\.0\.1:(\d+)", log)
                if address and "listening on" in log.lower():
                    return process, int(address[1])
                if process.poll() is not None:
                    raise RuntimeError("rclone serve exited before its endpoints started")
                time.sleep(.1)
            raise RuntimeError("rclone serve startup timeout")
        except BaseException:
            process.kill()
            process.wait()
            raise

    server, port = start("60s", root / "initial.log")
    try:
        try:
            call(port, "operations/list", {"fs": str(remote), "remote": ""}, authorized=False)
            raise AssertionError("Unauthenticated RC request succeeded")
        except HTTPError as error:
            assert error.code == 401
        subprocess.run([engine, *config, "copyto", str(source), "test:" + source.name],
                       env=env, check=True, timeout=30)
        stats = call(port, "vfs/stats")["diskCache"]
        queue = call(port, "vfs/queue")["queue"]
        assert stats["uploadsQueued"] == 1
        assert queue[0]["name"] == source.name
        assert not (remote / source.name).exists()
    finally:
        server.kill()
        server.wait()


    server, port = start("1s", root / "restart.log")
    try:
        for _ in range(100):
            if (remote / source.name).exists() and call(port, "vfs/stats")["diskCache"]["uploadsInProgress"] == 0:
                break
            time.sleep(.1)
        assert (remote / source.name).read_bytes() == content
        assert call(port, "vfs/stats")["diskCache"]["uploadsQueued"] == 0
        print("PASS authenticated RC, Unicode queue entry, retained cache and upload after forced rclone exit")
    finally:
        server.kill()
        server.wait()


if __name__ == "__main__":
    run()
