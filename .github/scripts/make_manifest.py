"""Builds the Jellyfin plugin catalog (manifest.json) for a release.

Usage: make_manifest.py ZIP DOWNLOAD_URL IMAGE_URL OUTPUT [PREVIOUS_MANIFEST]

The new version goes first; the versions of the previous manifest are kept, so older ones stay installable.
"""
import datetime
import hashlib
import json
import os
import sys
import zipfile

zip_path, download_url, image_url, output = sys.argv[1:5]
previous = sys.argv[5] if len(sys.argv) > 5 else None

with zipfile.ZipFile(zip_path) as z:
    meta = json.loads(z.read("meta.json"))
with open(zip_path, "rb") as f:
    checksum = hashlib.md5(f.read()).hexdigest()  # Jellyfin checks packages with MD5

versions = []
if previous and os.path.exists(previous):
    with open(previous, encoding="utf-8") as f:
        for plugin in json.load(f):
            if plugin["guid"] == meta["guid"]:
                versions = [v for v in plugin["versions"] if v["version"] != meta["version"]]

versions.insert(0, {
    "version": meta["version"],
    "changelog": meta["changelog"],
    "targetAbi": meta["targetAbi"],
    "sourceUrl": download_url,
    "checksum": checksum,
    "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
})
versions.sort(key=lambda v: [int(n) for n in v["version"].split(".")], reverse=True)

manifest = [{
    "guid": meta["guid"],
    "name": meta["name"],
    "description": meta["description"],
    "overview": meta["overview"],
    "owner": meta["owner"],
    "category": meta["category"],
    "imageUrl": image_url,
    "versions": versions,
}]
with open(output, "w", encoding="utf-8", newline="\n") as f:
    json.dump(manifest, f, ensure_ascii=False, indent=2)
    f.write("\n")
print("manifest:", ", ".join(v["version"] for v in versions))
