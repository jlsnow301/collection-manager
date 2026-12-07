# Local RimWorld installer

From the repository root in PowerShell, run:

```powershell
.\scripts\install.ps1
```

If RimWorld is running, the script finds its install folder from the running process, requests a normal exit, and waits up to 30 seconds for it to close. It stops if the game doesn't exit; it does not force-kill or restart the game.

If RimWorld is already closed, pass its install folder explicitly:

```powershell
.\scripts\install.ps1 -RimWorldPath '<RimWorld install directory>'
```

The script builds the mod in Release mode, copies `Collections.dll` into the existing `Mods/Collections/Assemblies` directory, and verifies the installed DLL's SHA-256 against the build. If the game is closed and no path is supplied, it only builds and leaves the DLL in the repository's `Assemblies` directory.
