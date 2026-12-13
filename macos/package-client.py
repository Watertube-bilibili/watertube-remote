#!/usr/bin/env python3
"""Build macOS controller bundles while preserving Darwin modes and symlinks on Windows."""
import argparse
import copy
import hashlib
import json
import os
from pathlib import Path
import plistlib
import shutil
import struct
import subprocess
import tempfile
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
HIDDEN = getattr(subprocess, "CREATE_NO_WINDOW", 0)
VERSION = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))["version"]
RUNTIME = "45.7.0"
HASHES = {
    "arm64": "6ccded869a1211225ae94258a0988429fe02aedbdafd979e09fb91c9445a01b3",
    "x64": "1c1610dd4f2176690ad8b89a4db62f1beef155c05db372bd5c5c4493f5bc3091",
}
APP = "WaterTube Remote.app"
CONTENTS = APP + "/Contents/"
RESOURCES = CONTENTS + "Resources/"
CONTROLLER = RESOURCES + "app/"


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def runtime(arch):
    cache = Path(os.environ.get("WT_ELECTRON_CACHE", Path.home() / ".cache" / "watertube-remote"))
    cache.mkdir(parents=True, exist_ok=True)
    name = f"electron-v{RUNTIME}-darwin-{arch}.zip"
    file = cache / name
    if not file.exists() or sha256(file) != HASHES[arch]:
        url = f"https://github.com/electron/electron/releases/download/v{RUNTIME}/{name}"
        with tempfile.TemporaryDirectory(dir=cache) as tmp:
            candidate = Path(tmp) / name
            subprocess.run(["curl", "--disable", "--fail", "--retry", "2", "--location", "--proto", "=https",
                            "--max-time", "300", "--output", str(candidate), url], check=True, creationflags=HIDDEN)
            if sha256(candidate) != HASHES[arch]:
                raise ValueError("Electron runtime digest mismatch")
            candidate.replace(file)
    return file


def icon():
    # Repackage the PNG sizes from the native app icon without rasterizing again.
    source = ROOT / "native" / "assets" / "icon.ico"
    if not source.exists():
        return (ROOT / "macos" / "WaterTube.icns").read_bytes()
    container = source.read_bytes()
    labels = {16: b"icp4", 32: b"icp5", 64: b"icp6", 128: b"ic07", 256: b"ic08"}
    chunks = []
    for index in range(struct.unpack_from("<H", container, 4)[0]):
        width, length, offset = struct.unpack_from("<B7xII", container, 6 + index * 16)
        data = container[offset:offset + length]
        code = labels.get(width or 256)
        if code and data.startswith(b"\x89PNG"):
            chunks.append(code + struct.pack(">I", len(data) + 8) + data)
    body = b"".join(chunks)
    return b"icns" + struct.pack(">I", len(body) + 8) + body if chunks else None


def add(bundle, name, data):
    info = ZipInfo(name)
    info.create_system = 3
    info.external_attr = 0o100644 << 16
    bundle.writestr(info, data, compress_type=ZIP_DEFLATED)


def build(arch, staging, pinned):
    suffix = "-Private" if pinned else ""
    target = DIST / f"WaterTube-Remote-macOS-{arch}{suffix}.zip"
    bundle_path = staging / target.name
    mark = icon()
    with ZipFile(runtime(arch)) as original, ZipFile(bundle_path, "w", compression=ZIP_DEFLATED) as bundle:
        for old in original.infolist():
            name = old.filename
            if not name.startswith("Electron.app/"):
                if name in ("LICENSE", "LICENSES.chromium.html", "version"):
                    add(bundle, RESOURCES + name, original.read(old))
                continue
            if name.endswith("/Resources/default_app.asar"):
                continue
            entry = copy.copy(old)
            entry.filename = APP + name[len("Electron.app"):]
            if entry.filename == CONTENTS + "Info.plist":
                info = plistlib.loads(original.read(old))
                info.update({
                    "CFBundleName": "WaterTube Remote", "CFBundleDisplayName": "水管远控",
                    "CFBundleIdentifier": "com.watertube.remote." + ("privateclient" if pinned else "desktop"),
                    "CFBundleShortVersionString": VERSION, "CFBundleVersion": VERSION,
                    "LSApplicationCategoryType": "public.app-category.utilities"
                })
                if mark:
                    info["CFBundleIconFile"] = "WaterTube.icns"
                for key in ["NSCameraUsageDescription", "NSMicrophoneUsageDescription", "NSAppTransportSecurity"]:
                    info.pop(key, None)
                add(bundle, entry.filename, plistlib.dumps(info))
                continue
            # Keep executable and helper basenames unchanged. Python copies UNIX
            # symlink bodies directly, even on hosts without symlink privileges.
            with original.open(old) as src, bundle.open(entry, "w") as dst:
                shutil.copyfileobj(src, dst, 1024 * 1024)
        if mark:
            add(bundle, RESOURCES + "WaterTube.icns", mark)
        meta = {"name": "watertube-remote", "productName": "水管远控", "version": VERSION,
                "main": "main.cjs", "pinned": pinned}
        add(bundle, CONTROLLER + "package.json", json.dumps(meta).encode())
        add(bundle, CONTROLLER + "main.cjs", (ROOT / "macos" / "main.cjs").read_bytes())
        for file in sorted((staging / "public").rglob("*")):
            if file.is_file():
                add(bundle, CONTROLLER + file.relative_to(staging).as_posix(), file.read_bytes())

    with ZipFile(bundle_path) as bundle:
        if bundle.testzip():
            raise ValueError("Corrupt controller archive")
        executable = bundle.getinfo(CONTENTS + "MacOS/Electron")
        if not ((executable.external_attr >> 16) & 0o111):
            raise ValueError("Mach-O executable permissions missing")
        if not any((entry.external_attr >> 16) & 0o170000 == 0o120000 for entry in bundle.infolist()):
            raise ValueError("Framework symlinks missing")
        with bundle.open(executable) as binary:
            magic, cpu = struct.unpack("<II", binary.read(8))
            if magic != 0xfeedfacf or cpu != {"arm64": 0x0100000c, "x64": 0x01000007}[arch]:
                raise ValueError("Wrong Mach-O architecture")
        for required in ["main.cjs", "package.json", "public/index.html", "public/js/app.js", "public/js/native-peer.js"]:
            bundle.getinfo(CONTROLLER + required)
    bundle_path.replace(target)
    print(f"[macOS] {target}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--arch", choices=HASHES, action="append")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=DIST) as temp:
        stage = Path(temp)
        pin = json.loads(subprocess.check_output(
            ["node", str(ROOT / "scripts" / "controller-assets.js"), str(stage / "public")], creationflags=HIDDEN))
        for architecture in (args.arch or HASHES):
            build(architecture, stage, pin)
