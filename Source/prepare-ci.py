"""Extract pinned public build references in an isolated directory. No game files."""
from hashlib import sha256
from pathlib import Path
from sys import argv
from urllib.request import urlopen
from zipfile import ZipFile

packages = (
    ("bep", "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip",
     "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755"),
    ("unity", "https://api.nuget.org/v3-flatcontainer/unityengine.modules/2021.3.33/unityengine.modules.2021.3.33.nupkg",
     "d32d34526d89958c63220d3a5ce26c5c44c11bfd411a2e1fbc3200088ef160c4"),
    ("steam", "https://github.com/rlabrecque/Steamworks.NET/releases/download/2025.162.1/Steamworks.NET-Standalone_2025.162.1.zip",
     "6845f63d9a86b98cc88df927f17531867d52d0bfd38f62c4d4d7ab953ae8b323"),
)

def prepare(root):
    root.mkdir(parents=True, exist_ok=True)
    for folder, url, digest in packages:
        target = root / (folder + ".zip")
        if not target.exists():
            with urlopen(url, timeout=90) as response:
                data = response.read(16 * 1024 * 1024)
            if sha256(data).hexdigest() != digest:
                raise ValueError("Download digest mismatch for " + folder)
            target.write_bytes(data)
        if sha256(target.read_bytes()).hexdigest() != digest:
            raise ValueError("Cached digest mismatch for " + folder)
        print("Verified", folder, digest)
        with ZipFile(target) as archive:
            archive.extractall(root / folder)

if __name__ == "__main__":
    prepare(Path(argv[1]))
