"""Build a self-contained macOS client and companion from any .NET 10 build host."""
import argparse
import pathlib
import plistlib
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

root = pathlib.Path(__file__).resolve().parents[1]
version = ET.parse(root / "src/Directory.Build.props").findtext(".//Version")
parser = argparse.ArgumentParser()
parser.add_argument("arch", choices=("arm64", "x64"))
parser.add_argument("--out", type=pathlib.Path, default=root / "dist" / version)
args = parser.parse_args()
rid = "osx-" + args.arch
args.out.mkdir(exist_ok=True, parents=True)
archive = args.out.resolve() / ("VibeCoder-macOS-" + args.arch + ".zip")


def publish(project, destination):
    subprocess.run(["dotnet", "publish", "src/VibeCoder." + project, "-r", rid,
                    "-c", "Release", "--self-contained", "true", "-o", str(destination)],
                   cwd=root, check=True)


def check_mach(path):
    with path.open("rb") as binary:
        magic, cpu = struct.unpack("<II", binary.read(8))
    if magic != 0xfeedfacf or cpu != {"arm64": 0x100000c, "x64": 0x1000007}[args.arch]:
        raise ValueError(f"{path.name} does not match {rid}")


with tempfile.TemporaryDirectory(prefix="vibecoder-apple-") as work:
    app = pathlib.Path(work) / "VibeCoder.app"
    contents = app / "Contents"
    mac = contents / "MacOS"
    res = contents / "Resources"
    res.mkdir(parents=True)
    publish("Desktop", mac)
    publish("Server", mac / "Server")
    for exe in (mac / "VibeCoder.Desktop", mac / "Server/VibeCoder.Server"):
        check_mach(exe)
        exe.chmod(0o755)
    for dependency in ("libAvaloniaNative.dylib", "libSkiaSharp.dylib", "libe_sqlite3.dylib",
                       "Server/libe_sqlite3.dylib", "VibeCoder.Client.dll", "Server/VibeCoder.Runtime.dll"):
        if not (mac / dependency).is_file():
            raise FileNotFoundError(dependency)
    (res / "VibeCoder.icns").write_bytes((root / "build/VibeCoder.icns").read_bytes())
    (contents / "Info.plist").write_bytes(plistlib.dumps({
        "CFBundlePackageType": "APPL", "CFBundleName": "VibeCoder",
        "CFBundleDisplayName": "VibeCoder", "CFBundleIdentifier": "app.vibecoder.desktop",
        "CFBundleExecutable": "VibeCoder.Desktop", "CFBundleIconFile": "VibeCoder.icns",
        "CFBundleInfoDictionaryVersion": "6.0", "CFBundleVersion": version,
        "CFBundleShortVersionString": version, "NSHighResolutionCapable": True,
        "NSLocalNetworkUsageDescription": "Подключение устройств к выбранному проекту VibeCoder.",
    }))
    if sys.platform == "darwin":
        subprocess.run(["codesign", "--force", "--deep", "--sign", "-", str(app)], check=True)
        subprocess.run(["codesign", "--verify", "--deep", str(app)], check=True)
        subprocess.run(["ditto", "-c", "-k", "--keepParent", str(app), str(archive)], check=True)
    else:
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=5) as z:
            for path in sorted(app.rglob("*")):
                if not path.is_file() or path.suffix == ".pdb":
                    continue
                item = zipfile.ZipInfo.from_file(path, path.relative_to(work).as_posix())
                item.create_system = 3
                executable = path.name in ("VibeCoder.Desktop", "VibeCoder.Server", "createdump")
                item.external_attr = (0o100755 if executable else 0o100644) << 16
                z.writestr(item, path.read_bytes(), compress_type=zipfile.ZIP_DEFLATED)
    with zipfile.ZipFile(archive) as z:
        if z.testzip() is not None:
            raise ValueError("Invalid bundle archive")
        for exe in ("VibeCoder.Desktop", "Server/VibeCoder.Server"):
            if not (z.getinfo("VibeCoder.app/Contents/MacOS/" + exe).external_attr >> 16) & 0o111:
                raise ValueError("Executable flag missing: " + exe)
    print(archive)
