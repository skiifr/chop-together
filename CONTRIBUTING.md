# Contributing

Bug reports from two real PCs help most. Use the [bug form](https://github.com/skiifr/chop-together/issues/new/choose).

## Build and test

You need Windows, PowerShell 7, Python 3, a .NET SDK and .NET Framework 4.8. No game files are needed.

```powershell
python Source/prepare-ci.py refs
./Source/test-offline.ps1 -Refs refs
./build.ps1
```

The first command downloads BepInEx, the Unity reference assemblies and Steamworks.NET, and checks their SHA-256. `build.ps1` writes the release ZIP to `dist/`. The same source and tools give the same bytes.

The tests use stand-ins for Unity and Steam. A pass does not prove that the real game or a real connection works.

- Add a test for each fix, and check that it fails without the fix.
- Never commit game files, saves, logs, Steam IDs or keys.
- `CT_HARNESS` in the source marks hooks for a private test rig. Normal builds leave them out.
