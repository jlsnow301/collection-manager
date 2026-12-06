# Forking Someone Else's Mod: From Build Failure to Working

> **You will hit this 100% of the time when forking a mod.** The material below comes from a real diagnosis: `Out of Combat Move Speed Boost (Continued)` was imported verbatim and failed to build.

## Symptom

You pull the source from the Workshop or GitHub, run `dotnet build`, and get a wall of errors:

```
error CS0246: The type or namespace name 'Faction' could not be found
error CS0246: The type or namespace name 'IAttackTarget' could not be found
error CS0246: The type or namespace name 'HarmonyPatchAttribute' could not be found
error CS0103: The name 'Pawn_DraftController' does not exist in the current context
```

**Seeing whole batches of `Verse` / `HarmonyLib` types "not found"? Do not suspect the API version — 99% of the time the reference paths are broken.**

## Root cause: absolute paths in the csproj pointing at the original author's machine

### Named case: a real out-of-combat move-speed mod (author name redacted)

The original csproj, with the author's home directory redacted to `<author-home>`. This is the *shape* of the problem, not a file to copy:

```xml
<Reference Include="0Harmony">
  <HintPath>/home/<author-home>/.local/share/Steam/steamapps/workshop/content/294100/2009463077/Current/Assemblies/0Harmony.dll</HintPath>
  <Private>False</Private>
</Reference>
<Reference Include="Assembly-CSharp">
  <HintPath>/home/<author-home>/.local/share/Steam/steamapps/common/RimWorld/RimWorldLinux_Data/Managed/Assembly-CSharp.dll</HintPath>
</Reference>
```

Three problems stacked on top of each other:

| Problem | What it looks like |
|---|---|
| **The path is someone else's home directory** | `/home/<author-home>/...` — the author was on Linux; that path does not exist on your machine |
| **The game layout is the Linux one** | `RimWorldLinux_Data/Managed/` — on macOS it is `Contents/Resources/Data/Managed/`, on Windows `RimWorldWin64_Data/Managed/` |
| **`OutputPath` points at their machine too** | the build tries to write to `/home/<author-home>/...`, and MSBuild reports `Operation not supported : '/home/<author-home>'` |

Two further issues compound it:

| Problem | How it showed up in this case |
|---|---|
| **Old-style MSBuild format** | `ToolsVersion="4.0"` + `<TargetFrameworkVersion>v4.8</TargetFrameworkVersion>`, not SDK-style `<TargetFramework>net472</TargetFramework>`. So the configuration names are `Debug`/`Release` rather than `Release-1.5` |
| **Vendored NuGet packages** | `packages/Microsoft.NETFramework.ReferenceAssemblies.net48.1.0.3/` was committed into the source tree instead of using the global cache |

### The general pattern

This case is not an outlier — it is the ecosystem's norm. Old-style csproj files with absolute `HintPath` references are extremely common in RimWorld mods, because:

- Mod authors publish source, not build instructions, and a csproj that works on the author's machine is "good enough" for publishing.
- Mods are frequently developed on a different platform than they are played on.
- Workshop distributions bundle a prebuilt `Assemblies/` folder, so most authors never need their csproj to work anywhere else.

So treat "this csproj references my own machine" as the **default assumption** when forking, not as an unusual defect.

### The specific lesson from this case worth keeping

The fork shipped a multi-version layout. Inside it, the `L1.5` directory held **older build output whose assembly names differ from the current source** — the DLLs in there were not what the current `Source/` compiled to. If you had grabbed an assembly from there as a reference, you would have been compiling against a stale API surface with misleading type names, and the resulting errors would have looked like version mismatches rather than a stale-artifact problem.

**Lesson: in a multi-version mod directory, check whether `L1.5`/`v1.5` contains *source* or *build output* before you trust anything in it. Build output in a version directory is not a reference assembly you should compile against — use the game DLL or the NuGet ref package.**

## Fixes

### Option A: switch to NuGet packages (recommended, machine-independent)

Replace the whole `<Reference>` block with `PackageReference` and delete every `<HintPath>`:

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies.net48"
                    Version="1.0.3" PrivateAssets="all" />
  <PackageReference Include="Krafs.Rimworld.Ref" Version="1.5.4104" />
  <PackageReference Include="Lib.Harmony" Version="2.3.3" ExcludeAssets="runtime" />
</ItemGroup>
```

**Benefit**: changing machine, person, or game version no longer requires editing paths. `ExcludeAssets="runtime"` prevents Harmony from being copied into your output (at runtime it is supplied by the Harmony mod).

**Prerequisite**: the csproj must be SDK-style. Convert an old-style project first — see Option C.

### Option B: point at local absolute paths (emergency, fast but not portable)

Use the env vars from `README.md` so the paths are not hardcoded:

```
Assembly-CSharp.dll    → $RW_GAME_DLL
                         (Windows: <RimWorld>/RimWorldWin64_Data/Managed/Assembly-CSharp.dll
                          macOS:   <RimWorld>.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll
                          Linux:   <RimWorld>/RimWorldLinux_Data/Managed/Assembly-CSharp.dll)
UnityEngine.CoreModule → same directory
0Harmony.dll           → ~/.nuget/packages/lib.harmony/2.3.3/lib/net472/0Harmony.dll
OutputPath             → change to ./Assemblies/ or your mod directory
```

⚠️ **Never copy `0Harmony.dll` out of `Mods/`.** In the surveyed install there were 162 copies across 17 versions (1.2.0.1 ~ 2.4.1.0). *Your numbers will differ; the conflict is the point.* The only reliable source is the NuGet package `lib.harmony 2.3.3`.

### Option C: convert an old-style csproj to SDK-style

If the project uses `ToolsVersion="4.0"`, `PackageReference` may not take effect. The least painful route is to **recreate the csproj** from the template in `guides/new-mod-template.md`, keeping only the original project's `<Compile Include="*.cs" />` list.

## Pre-flight tool

`tools/verify-csharp.sh` detects this class of problem automatically:

```bash
./tools/verify-csharp.sh --list                    # find all candidate csproj files
./tools/verify-csharp.sh --project <path.csproj>   # verify
```

Sample output:

```
=== Reference pre-flight ===
  [!] Reference does not exist: /home/<author-home>/.../0Harmony.dll
  [!] Reference does not exist: /home/<author-home>/.../RimWorldLinux_Data/Managed/Assembly-CSharp.dll
  [!] Reference does not exist: /home/<author-home>/.../UnityEngine.CoreModule.dll
  [!] Reference does not exist: /home/<author-home>/.../UnityEngine.IMGUIModule.dll

  This is the most common problem when forking someone's mod: the csproj HintPath
  points at an absolute path on the original author's machine.
```

**It also auto-detects configuration names**, supporting both formats:
- SDK-style: `'$(Configuration)' == 'Release-1.5'`
- Old-style MSBuild: `'$(Configuration)|$(Platform)' == 'Debug|AnyCPU'`

If it detects `Release-1.5` it prefers that configuration, since that is the one matching the 1.5 game semantics.

## Multi-version directory layouts

Many mods split by game version, so **you must confirm which copy you are holding before you build**:

```
<ModName>/
├── Source/           ← which version is the root copy? Unknown
├── 1.1/              ← 1.1 Defs
└── 1.6/              ← 1.6 Defs
```

How to tell:
1. Read `<supportedVersions>` in `About.xml` — it lists the versions claimed.
2. Read `OutputPath` in the `csproj` — whichever version directory it points at is the version the root `Source/` was written for. In the case study it pointed at `1.6/Assemblies/`, meaning the root `Source/` was **written for 1.6**.
3. Check whether a `1.5/` directory exists — if it does, prefer it.

⚠️ **In the case study the root `Source/` was the 1.6 version.** Its `CustomGenHostility.cs` used the property pattern match `lord is { LordJob: LordJob_DefendAndExpandHive }` (C# 9+, `LangVersion 10`), while `About.xml` claimed support for 1.1 through 1.6. **Compiling that against a 1.5 game will hit further API differences on top of the path problems** — so verify each API with `./rwapi.sh game-only find <API>` before you start editing.

## Licensing

**Check the original mod's license before you fork**:

- Workshop mods **do not necessarily ship a LICENSE file.** In the surveyed install of 409 mods, more than half had none.
- Where a license does exist, MIT / BSD-3-Clause / GPL-3.0 are all mixed together. Verified examples: `Pick Up And Haul` = MIT, `RIMAPI` = GPL-3.0, `RT Solar Flare Shield` = GPL-3.0, `1201382956` = BSD-3-Clause. *Check your own copy — do not rely on this list.*
- The `<author>` field in `About.xml` tells you who the original author is.

**Personal use vs redistribution**:
- **Personal use**: editing files under `Mods/` is not distribution; there is essentially no legal risk.
- **Redistribution**: you must keep the original author's attribution, and linking code from a GPL mod makes your work GPL-3.0 as well.

**Recommended: make sure you're on a branch before you change anything** — not for licensing reasons, for rollback. Several hundred lines of edited C# with no version control is painful.

Many mods already ship a git repo (check for a `.git` directory, or a `github.com` URL in `About.xml`). If one exists, **use it**: create a branch (`git checkout -b my-change`) rather than re-initialising. That keeps the upstream history intact and makes syncing later painless. Only run `git init` when there is genuinely no repository.

## Full workflow

```bash
# 1. Back up the original mod (the game reads this directory)
cd "<your Mods directory>"
cp -R "<Mod Name>" "/tmp/<mod>-backup"

# 2. Make sure you have a rollback point
cd "<Mod Name>"
if [ -d .git ]; then
  git checkout -b my-change       # repo already exists — branch, don't re-init
else
  cd "<ModName>/Source/<ModProject>"
  git init && git add -A && git commit -m "Original state, unmodified"
fi

# 3. Identify the correct version directory (see "Multi-version directory layouts" above)

# 4. Fix the csproj references (Option A/B/C)

# 5. Verify the build
cd <this skill directory>
./tools/verify-csharp.sh --project "<your Mods dir>/<Mod Name>/Source/<ModProject>/<ModProject>.csproj"

# 6. Copy the build output back into Assemblies/
```

**Do not forget step 6**: once `OutputPath` is fixed the output lands in the right place by itself. But if you patched the paths by hand under Option B, you must copy it back manually.
