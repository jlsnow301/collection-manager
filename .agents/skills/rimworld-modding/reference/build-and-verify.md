# Build and Verify (General)

> This document covers **only build knowledge that applies to any RimWorld mod**.
> Anything specific to one project belongs in that project's own docs.

## Tools

```bash
# List every csproj found on this machine
./tools/verify-csharp.sh --list

# Verify a specific project (--project is required)
./tools/verify-csharp.sh --project <path.csproj>

# Build only one configuration
./tools/verify-csharp.sh --project <p> --cfg Release-1.5

# Conclusion only
./tools/verify-csharp.sh --project <p> --quiet
```

The script does four things:
1. **Reference pre-flight** — detects `HintPath` entries in the csproj that point at someone else's machine (the most common failure when forking)
2. **Configuration auto-detection** — supports both SDK-style and old-style MSBuild formats
3. **Trap pre-flight** — legacy mutant API names, one-way `#if RIMWORLD_1_6`
4. **Build + attribution** — on failure, prints the full stderr and points at the most likely cause

**`--project` is mandatory** — the script does not guess which mod you meant. Picking the wrong one out of a large `Mods/` folder would be meaningless.

## Target framework and configuration

| Item | Value |
|---|---|
| Target framework for RimWorld 1.5 | **`net472`** (not .NET 8) |
| Compile configuration | **`Release-1.5`** (`DefineConstants=RIMWORLD_1_5`) |
| API reference | NuGet `Krafs.Rimworld.Ref 1.5.4104` |
| Harmony | NuGet `Lib.Harmony 2.3.3`, with `ExcludeAssets="runtime"` |

> The specific game build these were measured against is 1.5.4409 rev1090. Confirm the configuration name and the ref package version against your own project rather than copying them blindly.

**Reference the API via NuGet packages, never hardcoded paths** — so nothing has to change when the machine, the person, or the game version changes:

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies.net472"
                    Version="1.0.3" PrivateAssets="all" />
  <PackageReference Include="Krafs.Rimworld.Ref" Version="1.5.4104" />
  <PackageReference Include="Lib.Harmony" Version="2.3.3" ExcludeAssets="runtime" />
</ItemGroup>
```

What `ExcludeAssets="runtime"` does: `HarmonyLib` resolves at compile time, but `0Harmony.dll` never lands in the output directory — at runtime it is supplied by the standalone Harmony mod (`brrainz.harmony`, Workshop 2009463077), and `About.xml` declares the ordering with `loadAfter`.

**Never distribute `0Harmony.dll`.** In the install surveyed while writing this document, 409 installed mods contained **162 copies of `0Harmony.dll` — 66 distinct binaries across 17 versions** (1.2.0.1 ~ 2.4.1.0). RimWorld only loads the copy the Harmony mod provides. Grabbing an arbitrary one out of `Mods/` gets you the wrong version. *Your numbers will differ; the rule does not.*

## Reliable sources for the three DLLs

| DLL | Source | Notes |
|---|---|---|
| RimWorld API | NuGet `Krafs.Rimworld.Ref 1.5.4104` | the compile reference |
| RimWorld API (real) | `$RW_GAME_DLL` — the game's own `Assembly-CSharp.dll` | the runtime truth |
| Harmony | NuGet `lib.harmony/2.3.3/lib/net472/0Harmony.dll` | the only reliable source |

**Compile reference ≠ runtime truth.** They differ, and the differences are exactly where your mod breaks at runtime while compiling cleanly. Run `./tools/rwapi.sh diff` for the current list. One 1.5.4409 example is the mutant API gaining a `PlayerControlled` suffix — see "Two sources of truth" in `README.md`. Whether those specific renames apply to your build depends on your game version.

**The managed directory is platform-specific:**

| Platform | Path |
|---|---|
| Windows | `<RimWorldInstall>/RimWorldWin64_Data/Managed/Assembly-CSharp.dll` |
| macOS | `<RimWorldInstall>/RimWorld.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll` |
| Linux | `<RimWorldInstall>/RimWorldLinux_Data/Managed/Assembly-CSharp.dll` |

On macOS the game is a `.app` bundle, so the assemblies are **not** next to the executable — they are under `Contents/Resources/Data/Managed/`, while `Mods/` sits at the top level of the bundle. Set `RW_GAME_DLL` rather than hardcoding either.

## Required About.xml fields

```xml
<ModMetaData>
    <name>Your Mod Name</name>
    <author>YourName</author>
    <packageId>yourname.yourmod</packageId>      <!-- lowercase, no spaces, globally unique -->
    <description>One line.</description>
    <supportedVersions>
        <li>1.5</li>                             <!-- omitting 1.5 means 1.5 will not load it -->
    </supportedVersions>
    <modDependencies>
        <li><packageId>brrainz.harmony</packageId><displayName>Harmony</displayName></li>
    </modDependencies>
    <loadAfter>
        <li>brrainz.harmony</li>
    </loadAfter>
</ModMetaData>
```

For dependencies that differ per version, wrap them in `<modDependenciesByVersion>` containing `<v1.1>...<v1.6>`.

## Three type names that do not exist (do not write them)

| Easy to get wrong | Real path in 1.5 |
|---|---|
| `Verse.GameComponentUpdate` | `GameComponent.GameComponentUpdate()` is a **method**, not a type |
| `Verse.PathFinder` | `Verse.AI.PathFinder` |
| `RimWorld.RecipeDef` | `Verse.RecipeDef` |
| `RimWorld.WorldObject` | `RimWorld.Planet.WorldObject` |
| `Verse.Tile` | does not exist (the closest is `Verse.TileDef`) |

## Common compile errors and their causes

| Error | Cause | Fix |
|---|---|---|
| Batches of `Verse`/`HarmonyLib` types not found | the csproj `HintPath` points at someone else's machine | see `guides/forking-mods.md` |
| `CS0246: HarmonyLib` | missing `Lib.Harmony` PackageReference | add the package, with `ExcludeAssets="runtime"` |
| `CS0161: not all code paths return a value` | the `#if` version guard has no fallback branch | add `#error` or `throw` before `#endif` |
| `CS1061` / `CS0117` member does not exist | version difference | `./tools/rwapi.sh game-only find <keyword>` |
| `MSB3644` | missing .NET Framework reference assemblies | add the `Microsoft.NETFramework.ReferenceAssemblies.*` package |
| `MSB3191: Unable to create directory` | `OutputPath` points at a directory that does not exist | change it to a local path or `./Assemblies/` |
| `MSB3245: Could not resolve reference` | same cause, reference resolution failed | check that the file the `HintPath` names exists |

## Documentation errors to watch for

Forked projects very often ship a README whose build instructions were never run. The typical shape:

| What the doc says | Why it is wrong | What is usually correct |
|---|---|---|
| `-c Release-1.6` on a 1.5 mod | the config name belongs to the other branch | `-c Release-1.5` |
| ".NET 8 SDK" and "a 1.6 mod" | RimWorld mods target .NET Framework, not .NET 8 | `net472` and `1.5` |
| a csproj filename that does not exist | case or rename drift — e.g. `RIMAPI.csproj` vs `RimApi.csproj` | the name as it is actually on disk |

**Verify every build command in a project's docs by running it.** If a repository's own documentation was not kept in sync, its build instructions are the first thing to distrust.

⚠️ **csproj filenames are case-sensitive on Linux and Windows.** A `HintPath` that resolves on macOS — where the filesystem is case-insensitive by default — fails immediately elsewhere. If a project builds for you but not for a collaborator, check case before anything else.
