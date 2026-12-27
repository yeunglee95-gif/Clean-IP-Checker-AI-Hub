"""Package reviewed public files from HEAD, never from a running installation."""
import io
import json
import subprocess
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
VERSION = "1.3.12"
FOLDER = f"AI-Hub-{VERSION}"
COMMIT = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT).decode().strip()


def read(path):
    return subprocess.check_output(["git", "show", f"{COMMIT}:{path}"], cwd=ROOT)


def build():
    apps = read("ai-hub/apps.example.json")
    if json.loads(read("ai-hub/exits.example.json")) != {"exits": []}:
        raise ValueError("Public exit example must be empty")
    if f'AssemblyVersion("{VERSION}.0")' not in read("ai-hub/Native/Hub.cs").decode():
        raise ValueError("Check the release version")
    files = {
        "LICENSE": read("LICENSE"),
        "README.md": read("README.md").replace(b"(ai-hub/README.md", b"(README-TECHNICAL.md"),
        "README-TECHNICAL.md": read("ai-hub/README.md"),
        "apps.json": apps,
        "exits.json": b'{"exits":[]}\n',
        "Start AI Hub.cmd": b'@echo off\r\ncd /d "%~dp0"\r\nstart "" "Native\\AI Hub.exe"\r\n',
    }
    for name in ("NOTICE", "Native/AI Hub.exe", "Native/AI Hub.exe.config",
                 "apps.example.json", "exits.example.json", "assets/claude.png"):
        files[name] = read("ai-hub/" + name)
    for brand in ("chatgpt", "chatgpt-app", "claude", "claude-ai", "claude-code",
                  "claude-console", "codex", "openai-platform", "orca"):
        name = f"assets/brand/{brand}-22.png"
        files[name] = read("ai-hub/" + name)
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as archive:
        for name, data in files.items():
            entry = zipfile.ZipInfo(f"{FOLDER}/{name}")
            archive.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED)
    output = ROOT / f"{FOLDER}-win64.zip"
    with output.open("xb") as stream:
        stream.write(buf.getvalue())
    print(output)


if __name__ == "__main__":
    build()
