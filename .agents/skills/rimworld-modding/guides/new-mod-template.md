# New Mod Project Template

> Rationale: **do not put your own code inside a third-party vendor directory.** A vendored `RIMAPI/` is a GPL-3.0 fork; mixing your code in binds you to someone else's license and creates permanent conflicts when you sync upstream.
>
> Do this instead: **create a standalone mod project and copy the csproj structure from the template below.**

## Directory structure

```
RimWorld/Mods/YourMod/
├── About/
│   └── About.xml
├── Assemblies/
│   └── YourMod.dll          ← build output (copied in manually)
├── Defs/                     ← empty until you add items/buildings
│   ├── ThingDefs/
│   └── FactionDefs/
├── Source/
│   ├── YourMod.csproj
│   └── YourMod/
│       ├── YourMod.cs
│       └── ...
└── 1.6/                      ← multi-version directory (only if you skip the #if route)
```

## csproj template

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net472</TargetFramework>          <!-- required: RimWorld 1.5 is net472 -->
    <OutputType>Library</OutputType>
    <RootNamespace>YourMod</RootNamespace>              <!-- change -->
    <AssemblyName>YourMod</AssemblyName>                <!-- change -->
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <Version>0.1.0</Version>
  </PropertyGroup>

  <PropertyGroup Condition="'$(Configuration)' == 'Release-1.5'">
    <OutputPath>..\..\Assemblies\</OutputPath>          <!-- change to your output directory -->
    <DefineConstants>$(DefineConstants);RIMWORLD_1_5</DefineConstants>
  </PropertyGroup>

  <PropertyGroup Condition="'$(Configuration)' == 'Release-1.6'">
    <OutputPath>..\..\1.6\Assemblies\</OutputPath>
    <DefineConstants>$(DefineConstants);RIMWORLD_1_6</DefineConstants>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies.net472" Version="1.0.3" PrivateAssets="all" />

    <PackageReference Include="Krafs.Rimworld.Ref" Version="1.5.4104"
      Condition="'$(Configuration)' == 'Release-1.5' OR '$(Configuration)' == 'Debug'" />
    <PackageReference Include="Krafs.Rimworld.Ref" Version="1.6.4518"
      Condition="'$(Configuration)' == 'Release-1.6'" />

    <PackageReference Include="Lib.Harmony" Version="2.3.3" ExcludeAssets="runtime" />
  </ItemGroup>
</Project>
```

**Three things you must not change:**
1. `TargetFramework` must be `net472`.
2. `Lib.Harmony` must carry `ExcludeAssets="runtime"` — otherwise the build tries to bundle Harmony into the output, which collides with the Harmony mod in the ecosystem.
3. The 1.5/1.6 conditional binding on `Krafs.Rimworld.Ref`.

**What to change:** `RootNamespace`, `AssemblyName`, `Version`, the `Release-1.5` `OutputPath`, the directory name — and drop any mod-specific package references you do not actually need (e.g. a JSON library), since every dependency is something you inherit.

**If you do not need 1.6 compatibility** (you just want 1.5 to work), you can keep only the `Release-1.5` configuration. It is still worth keeping the structure in place: adding a guard later is cheap, whereas retrofitting one into a codebase that never had them is not.

## Build command

```bash
dotnet build "/path/to/YourMod/Source/YourMod.csproj" -c Release-1.5
```

If `dotnet` is not on your `PATH`, use the full path or set `RW_DOTNET` (see `README.md`).

## About.xml template

```xml
<?xml version="1.0" encoding="utf-8"?>
<ModMetaData>
    <name>Your Mod Name</name>
    <author>YourName</author>
    <packageId>yourname.yourmod</packageId>
    <description>One-line description.</description>
    <supportedVersions>
        <li>1.5</li>
    </supportedVersions>
    <modDependencies>
        <li>
            <packageId>brrainz.harmony</packageId>
            <displayName>Harmony</displayName>
        </li>
    </modDependencies>
    <loadAfter>
        <li>brrainz.harmony</li>
    </loadAfter>
</ModMetaData>
```

- `packageId` — the Workshop's unique identifier, format `author.modname`, lowercase, no spaces.
- `supportedVersions` — **must list `1.5`**, otherwise a 1.5 game will not load it.
- `loadAfter` — Harmony must come first; add `redeyedev.rimapi` if you depend on RIMAPI.
- **Never ship `0Harmony.dll`.** Installed mods carry many conflicting copies at many versions, and RimWorld only loads the one provided by the Harmony mod.

## Initializing a GameComponent

A `GameComponent` is how you hook the game's lifecycle:

```csharp
public class YourMod_GameComponent : GameComponent
{
    public YourMod_GameComponent(Game game) { }

    public override void GameComponentTick() { }   // every tick
    public override void ExposeData() { }         // save serialization
}
```

**Note**: in 1.5, `GameComponentUpdate` is a **method** (`GameComponent.GameComponentUpdate()`), not a separate type. The actual override point in 1.5 is `GameComponentTick()`. Verify the current name with `./tools/rwapi.sh type Verse.GameComponent` before you rely on it — see `guides/version-guards.md` for names that are easy to get wrong.

## Verify immediately after writing

```bash
./tools/verify-csharp.sh --project /path/to/YourMod/Source/YourMod.csproj
```

**Do not believe "it should compile."** The compiler does not lie.

## Working with a GPL-licensed dependency

If your new mod needs the capabilities of a GPL-3.0 library such as RIMAPI:

1. Add `redeyedev.rimapi` to `loadAfter` in `About.xml`.
2. Reference the built assembly at compile time:
   ```xml
   <Reference Include="RIMAPI">
     <HintPath>$(RimApiDir)/Assemblies/RIMAPI.dll</HintPath>
   </Reference>
   ```
3. ⚠️ **`RIMAPI.dll` is GPL-3.0.** Linking it means your mod is GPL-3.0 too. If you need to stay closed-source, **do not** link it — use the REST API (the HTTP interface RIMAPI exposes) instead.

**Settle this before you design the architecture, not after**: GPL contagion or REST.
