"""Collect license files from the modules linked into the official rclone binary."""
from concurrent.futures import ThreadPoolExecutor
from io import BytesIO
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
from urllib.request import urlopen
from zipfile import ZipFile


def escape(value):
    return re.sub(r"[A-Z]", lambda match: "!" + match[0].lower(), value)


def collect(dependency):
    module, version = dependency
    url = f"https://proxy.golang.org/{escape(module)}/@v/{escape(version)}.zip"
    prefix_length = len(module) + len(version) + 2
    try:
        with urlopen(url, timeout=60) as response:
            with ZipFile(BytesIO(response.read())) as archive:
                notices = {}
                for path in archive.namelist():
                    relative = path[prefix_length:]
                    name = PurePosixPath(relative).name.upper()
                    if re.match(r"^(LICENSE|LICENCE|COPYING|NOTICE|COPYRIGHT|AUTHORS|PATENTS)([._-]|$)", name):
                        if archive.getinfo(path).file_size < 2_000_000:
                            notices[relative] = archive.read(path)
                return module, version, notices, ""
    except Exception as error:
        return module, version, {}, str(error)


rclone = Path(sys.argv[1]).resolve()
destination = Path(sys.argv[2])
destination.mkdir(parents=True, exist_ok=True)
details = subprocess.check_output([rclone, "version", "--deps"], encoding="utf-8")
(destination / "dependencies.txt").write_text(details, encoding="utf-8")
version = re.search(r"^- github.com/rclone/rclone (v\S+)", details, re.MULTILINE)[1]
dependencies = re.findall(r"^- (\S+/\S+) (v\S+)$", details.split("Dependencies:", 1)[1], re.MULTILINE)
with urlopen(f"https://raw.githubusercontent.com/rclone/rclone/{version}/COPYING", timeout=30) as response:
    (destination / "rclone-COPYING.txt").write_bytes(response.read())
go_version = re.search(r"^- (go\S+)", details, re.MULTILINE)[1]
with urlopen(f"https://raw.githubusercontent.com/golang/go/{go_version}/LICENSE", timeout=30) as response:
    (destination / "Go-LICENSE.txt").write_bytes(response.read())
with ThreadPoolExecutor(max_workers=8) as pool:
    for module, version, notices, error in pool.map(collect, dependencies):
        if not notices:
            print(f"{module} {version}: {error or 'no notice in module archive'}")
            continue
        for relative, contents in notices.items():
            path = destination / module / version / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(contents)
