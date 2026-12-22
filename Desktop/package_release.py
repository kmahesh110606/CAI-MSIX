"""Build the Windows client archive and the hosted release manifest."""

import argparse
import hashlib
import json
import os
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit
from xml.etree import ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile


desktop = Path(__file__).resolve().parent
release = desktop / "bin" / "Release" / "net48"
website = desktop.parents[1] / "Server" / "website" / "static" / "website"

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--server-url", default=os.environ.get("CAI_SERVER_URL", ""))
parser.add_argument("--offline", action="store_true", help="Build a standalone archive without publishing any release metadata.")
parser.add_argument("--output", type=Path, help="Directory for the built archive and optional release manifest.")
parser.add_argument("--build-dir", type=Path, help="Use a specific desktop build directory.")
args = parser.parse_args()
release = (args.build_dir or release).resolve()

origin = args.server_url.strip()
if args.offline:
    if origin:
        parser.error("--offline cannot be used with a hosted server URL.")
    output = args.output or (desktop / "bin" / "Release" / "offline")
    if output.resolve() == website.resolve():
        parser.error("Use a separate output directory for offline builds.")
else:
    try:
        uri = urlsplit(origin)
        host = uri.hostname or ""
        port = uri.port
    except ValueError:
        parser.error("Use a hosted HTTPS origin for --server-url.")
    if (uri.scheme != "https" or "." not in host or ":" in host or
        host.replace(".", "").isdigit() or host.rstrip(".").endswith(".localhost") or
        any(char.isspace() for char in origin) or port == 0 or uri.username is not None or
        uri.path not in ("", "/") or "?" in origin or "#" in origin or "\\" in origin):
        parser.error("Provide a hosted HTTPS origin through --server-url or CAI_SERVER_URL, or build with --offline.")
    origin = origin.rstrip("/")
    output = args.output or website

version = ET.parse(desktop / "CAI.Desktop.csproj").findtext("PropertyGroup/Version")
widget = release / "WidgetDock"
if not all((widget / name).is_file() for name in ("CAI.WidgetDock.exe", "App.xbf", "CAI.WidgetDock.pri")):
    raise SystemExit("Publish WinApp/WidgetDock to the desktop WidgetDock directory first.")
voice = release / "VoiceWorker"
if not (voice / "CAI.VoiceWorker.exe").is_file():
    raise SystemExit("Publish WinApp/VoiceWorker to the desktop VoiceWorker directory first.")

config = ET.parse(release / "CAI Desktop.exe.config")
config.find("./appSettings/add[@key='CaiServerUrl']").set("value", origin)
output.mkdir(parents=True, exist_ok=True)
archive_path = output / "CAI-Desktop.zip"
temporary = archive_path.with_suffix(".zip.tmp")
with ZipFile(temporary, "w", ZIP_DEFLATED) as archive:
    for name in ("CAI Desktop.exe", "Newtonsoft.Json.dll", "pdf_tools.py", "search_index.py"):
        archive.write(release / name, name)
    archive.writestr("CAI Desktop.exe.config", ET.tostring(config.getroot(), encoding="utf-8", xml_declaration=True))
    for license_file in (desktop / "Assets").glob("*LICENSE*"):
        archive.write(license_file, license_file.name)
    for dependency in release.glob("*.dll"):
        if dependency.name != "Newtonsoft.Json.dll":
            archive.write(dependency, dependency.name)
    for component in (widget, voice, release / "Runtime"):
        for dependency in component.rglob("*"):
            if dependency.is_file() and dependency.suffix.lower() != ".pdb":
                archive.write(dependency, dependency.relative_to(release).as_posix())
temporary.replace(archive_path)

if not args.offline:
    with archive_path.open("rb") as package:
        digest = hashlib.file_digest(package, "sha256").hexdigest()
    metadata = {
        "version": version,
        "published_on": datetime.now(timezone.utc).date().isoformat(),
        "size_bytes": archive_path.stat().st_size,
        "sha256": digest,
    }
    manifest = output / "CAI-Desktop-release.json"
    pending = manifest.with_suffix(".json.tmp")
    pending.write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
    pending.replace(manifest)
print(archive_path)
