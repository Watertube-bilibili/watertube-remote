#!/usr/bin/env python3
"""Verify the public builds, then stage them and SHA256SUMS.txt in a clean directory."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import plistlib
import re
import shutil
import stat
import struct
import tempfile
from zipfile import BadZipFile, ZipFile


ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
PACKAGE = json.loads((ROOT / "package.json").read_bytes())
VERSION = PACKAGE["version"]
SETUP = "WaterTube-Remote-Win64-Setup.exe"
PORTABLE = "WaterTube-Remote-Win64-Portable.zip"
LITE = "WaterTube-Remote-Win64-Lite.zip"
WEB = "WaterTube-Remote-Web.zip"
SERVER = "WaterTube-Server-Standalone.zip"
ANDROID = "WaterTube-Remote-Android.apk"
MAC = {"WaterTube-Remote-macOS-arm64.zip": 0x0100000C, "WaterTube-Remote-macOS-x64.zip": 0x01000007}
WINDOWS = sorted([SETUP, PORTABLE, LITE])
FILES = sorted([*WINDOWS, WEB, SERVER, ANDROID, *MAC])
SUMS = "SHA256SUMS.txt"
ASSETS = {"index.html", "styles.css", "icon.svg", "manifest.webmanifest", "js/app.js", "js/native-peer.js"}
FONTS = {
    "fonts/HarmonyOS_Sans_SC_Regular.ttf": "297b088424be212207df2ce8b98e335468b782aa6b96832af0b8b773d711e2b1",
    "fonts/HarmonyOS_Sans_SC_Bold.ttf": "43a424b85e47fb53a17b3b32026a71801f86f8e022ca6798d186b47d39fa5f01",
    "fonts/LICENSE.txt": "b2ffec0e6269ee41c3b5fc0345ab37600b46d66ebea6c9c58ff37f517bdfa164",
}
DOCS = {"README.md", "DESIGN.md", "PRODUCT.md", "deploy/SETUP.md", "icon.svg"}
SERVER_FILES = DOCS | {
    "deploy/install-server.sh", "deploy/install-nat.sh", "deploy/compose.yaml", "deploy/Caddyfile",
    "server/signaling-server.js", "server/ice-servers.js", "server/tiny-ws.js",
}
# scripts/controller-assets.js injects this tag only in Android and macOS.
CSP = (b'<meta http-equiv="Content-Security-Policy" content="default-src \'self\'; script-src \'self\'; '
       b"style-src 'self'; img-src 'self' data: blob:; connect-src 'self' wss:; object-src 'none'; "
       b"base-uri 'none'; frame-src 'none'; form-action 'none'\">")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def public_bytes(data, label):
    # Check both plain text and embedded UTF-16LE strings without printing matches.
    raw = data.replace(b"\x00", b"")
    require(not re.search(rb"-----BEGIN [A-Z ]*(?:PRIVATE KEY|CERTIFICATE)-----|"
                          rb"<meta\b[^>]*\bwatertube-server\b|wss?://(?!203\.0\.113\.)(?:\d+\.){3}\d+",
                          raw, re.I), f"{label}: private endpoint or credential marker")


def check_fonts(z, prefix):
    for name, digest in FONTS.items():
        require(hashlib.sha256(z.read(prefix + name)).hexdigest() == digest, f"Unrecognized font resource: {name}")
    return {prefix + name for name in FONTS}


def check_assets(z, prefix, wrapped=False):
    for name in sorted(ASSETS):
        expected = (ROOT / "public" / name).read_bytes()
        if wrapped and name == "index.html":
            require(b"<head>" in expected, "Missing HTML head")
            expected = expected.replace(b"<head>", b"<head>" + CSP, 1)
        require(z.read(prefix + name) == expected, f"{prefix + name}: differs from public source")
        public_bytes(expected, name)
    return {prefix + name for name in ASSETS} | check_fonts(z, prefix)


def check_sources(z, names):
    for name in sorted(names):
        source = (ROOT / name).read_bytes()
        require(z.read(name) == source, f"{name}: differs from source")
        public_bytes(source, name)


def check_windows(exe, label):
    pe = struct.unpack_from("<I", exe, 0x3C)[0]
    require(exe.startswith(b"MZ") and exe[pe:pe + 6] == b"PE\0\0\x64\x86", f"{label}: expected x64 PE")
    # .NET csc embeds VS_FIXEDFILEINFO for each executable, including the uninstaller.
    major, minor, patch = map(int, VERSION.split("."))
    version = (major << 16 | minor, patch << 16)
    marker = "VS_VERSION_INFO\0\0".encode("utf-16le") + struct.pack("<II", 0xFEEF04BD, 0x10000)
    records = list(re.finditer(re.escape(marker), exe))
    require(records and all(struct.unpack_from("<4I", exe, m.end()) == version * 2 for m in records),
            f"{label}: expected file and product version {VERSION}.0")
    public_bytes(exe, label)


def check_portable(z):
    check_sources(z, DOCS)
    check_windows(z.read("WaterTubeRemote.exe"), "WaterTubeRemote.exe")
    digest = hashlib.sha256(z.read("datachannel.dll")).hexdigest()
    require(f"const dllSha = '{digest}'" in (ROOT / "scripts/peer-runtime.js").read_text(encoding="utf-8"),
            "datachannel.dll: runtime hash mismatch")
    notices = {"LICENSE", "SOURCE.txt", "libjuice.txt", "libsrtp.txt", "OpenSSL.txt", "usrsctp.txt"}
    for name in notices:
        public_bytes(z.read("licenses/libdatachannel/" + name), name)
    return DOCS | check_fonts(z, "") | {"WaterTubeRemote.exe", "datachannel.dll", "assets/icon.ico"} | {
        "licenses/libdatachannel/" + name for name in notices
    }


def check_server(z):
    check_sources(z, SERVER_FILES)
    command = "node server/signaling-server.js"
    require(json.loads(z.read("package.json")) == {
        "name": "watertube-server", "version": VERSION, "private": True,
        "scripts": {"start": command, "server": command}, "engines": PACKAGE["engines"],
    }, "Server package metadata mismatch")
    require(z.read("start.sh") == b'#!/bin/sh\nset -eu\ncd "$(dirname "$0")"\nexec node server/signaling-server.js\n',
            "Server start script mismatch")
    return SERVER_FILES | {"package.json", "start.sh"} | check_assets(z, "public/")


def manifest_attributes(data):
    """Read the root element of the binary Android XML emitted by aapt2."""
    require(data[:4] == b"\x03\x00\x08\x00", "Expected binary Android manifest")
    offset = 8
    strings = []
    while offset < len(data):
        kind, header, size = struct.unpack_from("<HHI", data, offset)
        require(8 <= header <= size <= len(data) - offset, "Invalid Android XML chunk")
        if kind == 1:  # Short UTF-16 strings in this project's manifest.
            count, _, flags, start = struct.unpack_from("<4I", data, offset + 8)
            require(not flags & 0x100 and count <= size // 4, "Unexpected Android string pool")
            for i in range(count):
                pos = offset + start + struct.unpack_from("<I", data, offset + header + i * 4)[0]
                length = struct.unpack_from("<H", data, pos)[0]
                strings.append(data[pos + 2:pos + 2 + length * 2].decode("utf-16le"))
        elif kind == 0x102:  # RES_XML_START_ELEMENT_TYPE
            element = offset + header
            name, start, stride, count = struct.unpack_from("<IHHH", data, element + 4)
            require(strings[name] == "manifest", "Invalid Android root element")
            attrs = {}
            for i in range(count):
                key, typ, value = struct.unpack_from("<I7xBI", data, element + start + stride * i + 4)
                attrs[strings[key]] = strings[value] if typ == 3 else value
            return attrs
        offset += size
    raise ValueError("Missing Android manifest element")


def check_android(z):
    manifest = z.read("AndroidManifest.xml")
    public_bytes(manifest, "AndroidManifest.xml")
    attrs = manifest_attributes(manifest)
    major, minor, patch = map(int, VERSION.split("."))
    require(attrs["package"] == "com.watertube.remote" and attrs["versionName"] == VERSION
            and attrs["versionCode"] == (major * 100 + minor) * 100 + patch, "Android package or version mismatch")
    for name in ("classes.dex", "resources.arsc", "res/xml/network_security_config.xml"):
        public_bytes(z.read(name), name)
    policy = z.read("res/xml/network_security_config.xml").replace(b"\0", b"")
    require(b"pin-set" not in policy and b"domain-config" not in policy, "Unexpected Android server policy")
    # The build script runs apksigner verify. Here we only check the expected signature layout.
    signatures = {n for n in z.namelist() if re.fullmatch(r"META-INF/[A-Z0-9_-]{1,8}\.(SF|RSA|EC|DSA)", n)}
    require(len(signatures) == 2 and len({Path(n).stem for n in signatures}) == 1
            and any(n.endswith(".SF") for n in signatures), "Missing APK signature files")
    return check_assets(z, "assets/public/", True) | signatures | {
        "AndroidManifest.xml", "classes.dex", "resources.arsc", "META-INF/MANIFEST.MF",
        "res/drawable-nodpi-v4/ic_launcher.png", "res/xml/network_security_config.xml",
    }


def mac_frameworks(z, base, cpu):
    """Allow only the Electron runtime layout shipped by macos/package-client.py."""
    frameworks = base + "Frameworks/"
    expected = set()
    for helper in ("Electron Helper", "Electron Helper (GPU)", "Electron Helper (Plugin)", "Electron Helper (Renderer)"):
        helper_base = frameworks + helper + ".app/Contents/"
        expected.update(helper_base + name for name in ("Info.plist", "PkgInfo", "MacOS/" + helper))
    for framework in ("Electron Framework", "Mantle", "ReactiveObjC", "Squirrel"):
        root = frameworks + framework + ".framework/"
        version = root + "Versions/A/"
        expected.update([version + framework, version + "Resources/Info.plist"])
        links = [framework, "Resources"]
        if framework == "Electron Framework":
            links.extend(["Libraries", "Helpers"])
            expected.update(version + name for name in (
                "Libraries/libffmpeg.dylib", "Libraries/libvk_swiftshader.dylib", "Libraries/vk_swiftshader_icd.json",
                "Helpers/app_shim_loader", "Helpers/chrome_crashpad_handler", "Resources/MainMenu.nib",
                "Resources/chrome_100_percent.pak", "Resources/chrome_200_percent.pak",
                "Resources/icudtl.dat", "Resources/resources.pak",
                "Resources/v8_context_snapshot." + ("arm64" if cpu == 0x0100000C else "x86_64") + ".bin",
            ))
            locales = {n for n in z.namelist() if re.fullmatch(re.escape(version) + r"Resources/[\w-]+\.lproj/locale\.pak", n)}
            require(locales, "Missing Electron locales")
            expected.update(locales)
        if framework == "Squirrel":
            expected.add(version + "Resources/ShipIt")
        for name in [*links, "Versions/Current"]:
            link = z.getinfo(root + name)
            target = "A" if name == "Versions/Current" else "Versions/Current/" + name
            require(stat.S_ISLNK(link.external_attr >> 16) and z.read(link) == target.encode(),
                    "Invalid Electron framework symlink")
            expected.add(root + name)
    return expected


def check_mac(z, cpu):
    base = "WaterTube Remote.app/Contents/"
    app = base + "Resources/app/"
    plist = z.read(base + "Info.plist")
    public_bytes(plist, "Info.plist")
    info = plistlib.loads(plist)
    require(info["CFBundleIdentifier"] == "com.watertube.remote.desktop"
            and info["CFBundleVersion"] == info["CFBundleShortVersionString"] == VERSION,
            "macOS bundle identifier or version mismatch")
    require(json.loads(z.read(app + "package.json")) == {
        "name": "watertube-remote", "productName": "水管远控", "version": VERSION,
        "main": "main.cjs", "pinned": None,
    }, "macOS controller metadata mismatch or pinned server")
    main = z.read(app + "main.cjs")
    require(main == (ROOT / "macos/main.cjs").read_bytes(), "macOS main.cjs differs from source")
    public_bytes(main, "main.cjs")
    exe = z.getinfo(base + "MacOS/Electron")
    with z.open(exe) as binary:
        require(exe.external_attr >> 16 & 0o111 and struct.unpack("<II", binary.read(8)) == (0xFEEDFACF, cpu),
                "Wrong macOS executable architecture or permissions")
    runtime = {base + n for n in ("Info.plist", "MacOS/Electron", "PkgInfo", "Resources/LICENSE",
                                  "Resources/LICENSES.chromium.html", "Resources/version",
                                  "Resources/electron.icns", "Resources/WaterTube.icns")}
    runtime.update(mac_frameworks(z, base, cpu))
    return runtime | {app + "package.json", app + "main.cjs"} | check_assets(z, app + "public/", True)


def verify(stage, files):
    setup = (stage / SETUP).read_bytes()
    check_windows(setup, SETUP)
    require((stage / PORTABLE).read_bytes() in setup, "Installer does not embed the public portable ZIP")
    for name in files:
        if name == SETUP:
            continue
        with ZipFile(stage / name) as z:
            entries = z.infolist()
            require(len(entries) == len(set(z.namelist())) and not z.comment, f"{name}: duplicates or ZIP comment")
            for entry in entries:
                path = entry.orig_filename
                require(path == entry.filename and not entry.comment
                        and not re.search(r"(^/|\\|:|//|(?:^|/)\.{1,2}(?:/|$))", path),
                        f"{name}: unsafe ZIP path")
                if stat.S_ISLNK(entry.external_attr >> 16):
                    require(name in MAC and re.fullmatch(r"WaterTube Remote\.app/Contents/Frameworks/[^/]+\.framework/"
                                                         r"(?:[^/]+|Versions/Current)", path),
                            f"{name}: unexpected symlink")
            if name in MAC:
                expected = check_mac(z, MAC[name])
            elif name == LITE:
                with ZipFile(stage / PORTABLE) as full:
                    expected = {e.filename for e in full.infolist() if not e.is_dir() and not e.filename.endswith(".ttf")}
                    require(all(full.read(path) == z.read(path) for path in expected), "Lite files differ from full build")
            elif name == WEB:
                expected = check_assets(z, "")
            else:
                expected = {ANDROID: check_android, PORTABLE: check_portable, SERVER: check_server}[name](z)
            require({e.filename for e in entries if not e.is_dir()} == expected, f"{name}: unexpected or missing files")
            dirs = {str(p) + "/" for n in expected for p in PurePosixPath(n).parents}
            for e in entries:
                if e.is_dir():
                    locale = name in MAC and re.fullmatch(r"WaterTube Remote\.app/Contents/Resources/[\w-]+\.lproj/", e.filename)
                    require(not e.file_size and (e.filename in dirs or locale), f"{name}: unexpected directory")
                else:
                    require(e.file_size, f"{name}: empty file")
            require(z.testzip() is None, f"{name}: ZIP integrity failure")


def check_output(output, files):
    require(not output.is_symlink() and not getattr(output, "is_junction", lambda: False)()
            and output.resolve() != DIST.resolve(), "Use a separate release directory")
    if output.exists():
        require(output.is_dir() and all(p.name in [*files, SUMS] and not p.is_symlink() and p.is_file()
                                        for p in output.iterdir()), "Output contains non-release entries")


def publish(output, files=FILES):
    check_output(output, files)
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent, prefix=".verify-") as tmp:
        stage = Path(tmp)
        for name in files:
            source = DIST / name
            require(not source.is_symlink() and source.is_file(), f"Expected a regular public build: {name}")
            shutil.copyfile(source, stage / name)
        verify(stage, files)
        lines = []
        for name in files:
            digest = hashlib.sha256()
            with (stage / name).open("rb") as stream:
                for block in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(block)
            lines.append(f"{digest.hexdigest()}  {name}\n")
        (stage / SUMS).write_bytes("".join(lines).encode("ascii"))
        check_output(output, files)
        output.mkdir(exist_ok=True)
        for name in [*files, SUMS]:
            (stage / name).replace(output / name)
    print(f"Verified {len(files)} public builds for v{VERSION} in {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help=f"dedicated release directory, e.g. dist/v{VERSION}")
    parser.add_argument("--windows-only", action="store_true", help="check the three Windows packages only")
    args = parser.parse_args()
    try:
        publish(args.output, WINDOWS if args.windows_only else FILES)
    except (ValueError, OSError, KeyError, IndexError, struct.error, BadZipFile) as error:
        parser.exit(1, f"Release verification failed: {error}\n")
