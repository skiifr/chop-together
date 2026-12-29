"""Pack the release: one plugin DLL and its notices. Usage: package.py DLL REPOSITORY OUTPUT"""
from hashlib import sha256
from pathlib import Path
import re
import sys
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

dll, root, out = map(Path, sys.argv[1:4])
version = re.search(r'ModVersion="([0-9.]+)"', (root / "Source/PeerProfile.cs").read_text("utf-8")).group(1)
folder = "BepInEx/plugins/ChopTogether/"
text = lambda name: (root / name).read_bytes().replace(b"\r\n", b"\n")
files = {
    folder + "ChopTogether.dll": dll.read_bytes(),
    folder + "README.txt": text("docs/package-readme.txt").replace(b"{version}", version.encode()),
}
if not re.search(rf"^## {re.escape(version)}$", text("CHANGELOG.md").decode(), re.M):
    raise SystemExit("Add this version to CHANGELOG.md")
target = out / f"ChopTogether-{version}.zip"
with ZipFile(target, "w") as archive:
    for name, data in files.items():
        archive.writestr(ZipInfo(name, (2026, 1, 1, 0, 0, 0)), data, ZIP_DEFLATED, 9)
line = f"{sha256(target.read_bytes()).hexdigest()}  {target.name}\n"
(out / "SHA256SUMS.txt").write_bytes(line.encode())
print(line, end="")
