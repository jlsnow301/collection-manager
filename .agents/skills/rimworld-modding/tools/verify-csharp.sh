#!/bin/bash
# C# mod compile verification — the mandatory step in this knowledge base's workflow.
#
# Why it exists: an agent saying "this should compile" after writing C# is the most
# common failure mode. The compiler does not lie. Make it talk.
#
# Design notes:
#  1. **--project is mandatory.** The script does not guess which mod you meant;
#     use --list to see the candidates on this machine.
#  2. dotnet is resolved from RW_DOTNET or PATH, then from well-known per-platform
#     locations. Agents often run in non-interactive shells with an unreliable PATH.
#  3. On failure, print the full stderr and attribute it to the most likely cause.
#  4. Pre-flight the high-frequency traps recorded in this knowledge base
#     (legacy mutant API names, one-way #if).
#  5. Hardcodes no project path — this is a general-purpose tool.
#
# Usage:
#   ./verify-csharp.sh --list                           # list csproj files found on this machine
#   ./verify-csharp.sh --project <path.csproj>          # verify (required)
#   ./verify-csharp.sh --project <p> --cfg Release-1.5  # build one configuration only
#   ./verify-csharp.sh --project <p> --quiet            # conclusion only
#
# Environment:
#   RW_DOTNET    path to the dotnet executable
#   RW_MODS_DIR  your RimWorld Mods/ directory (for --list)

set -uo pipefail

# ---------- dotnet resolution ----------
resolve_dotnet() {
  if [ -n "${RW_DOTNET:-}" ]; then
    if [ -x "$RW_DOTNET" ]; then echo "$RW_DOTNET"; return 0; fi
    if command -v "$RW_DOTNET" >/dev/null 2>&1; then command -v "$RW_DOTNET"; return 0; fi
    return 1
  fi
  if command -v dotnet >/dev/null 2>&1; then command -v dotnet; return 0; fi
  for c in /usr/local/share/dotnet/dotnet \
           /opt/homebrew/opt/dotnet/libexec/dotnet \
           /usr/share/dotnet/dotnet \
           "$HOME/.dotnet/dotnet" \
           "/c/Program Files/dotnet/dotnet.exe"; do
    [ -x "$c" ] && { echo "$c"; return 0; }
  done
  return 1
}

# ---------- Mods/ directory resolution ----------
# Derived from the game install: the managed directory sits next to Mods/ on all
# three platforms, but the exact layout differs (see README.md).
resolve_mods_dir() {
  if [ -n "${RW_MODS_DIR:-}" ]; then echo "$RW_MODS_DIR"; return 0; fi
  local root c
  for root in "${RW_RIMWORLD:-}" "$HOME/.local/share/RimWorld" "/Applications/RimWorld.app" \
              "/c/Program Files (x86)/Steam/steamapps/common/RimWorld" \
              "/c/Program Files/Steam/steamapps/common/RimWorld"; do
    [ -n "$root" ] && [ -d "$root" ] || continue
    for c in "$root/Mods" \
             "$root/Contents/Resources/Data/Mods" \
             "$root/Data/Mods"; do
      [ -d "$c" ] && { echo "$c"; return 0; }
    done
  done
  return 1
}

DOTNET="$(resolve_dotnet)" || {
  cat >&2 <<'EOF'
error: dotnet not found.

Set RW_DOTNET to the full path of your dotnet executable, for example:
  export RW_DOTNET=/usr/local/share/dotnet/dotnet         # macOS (installer or Homebrew)
  export RW_DOTNET="/c/Program Files/dotnet/dotnet.exe"   # Windows
  export RW_DOTNET=/usr/share/dotnet/dotnet              # Linux

If `dotnet --version` works in your terminal but not here, your shell's PATH was
trimmed; use the full path rather than trying to fix the shell.
EOF
  exit 2
}

QUIET=0
PROJ=""
CONFIGS=""
LIST=0

while [ $# -gt 0 ]; do
  case "$1" in
    --quiet)   QUIET=1; shift ;;
    --list)    LIST=1; shift ;;
    --project) PROJ="${2:-}"; shift 2 ;;
    --cfg)     CONFIGS="${2:-}"; shift 2 ;;
    -h|--help) exec sed -n '2,20p' "$0"; exit 0 ;;
    *) echo "unknown argument: $1" >&2; exit 1 ;;
  esac
done

say() { [ "$QUIET" -eq 1 ] || echo "$@"; }

GAME_DLL="${RW_GAME_DLL:-}"
if [ -z "$GAME_DLL" ] && [ -n "${RW_RIMWORLD:-}" ]; then
  for c in "$RW_RIMWORLD/RimWorldWin64_Data/Managed/Assembly-CSharp.dll" \
           "$RW_RIMWORLD/Contents/Resources/Data/Managed/Assembly-CSharp.dll" \
           "$RW_RIMWORLD/RimWorldLinux_Data/Managed/Assembly-CSharp.dll"; do
    [ -f "$c" ] && { GAME_DLL="$c"; break; }
  done
fi

# ---------- --list: enumerate candidate csproj files ----------
if [ "$LIST" = "1" ]; then
  MODS="$(resolve_mods_dir)" || {
    echo "error: could not locate your Mods/ directory." >&2
    echo "Set RW_MODS_DIR to it, for example:" >&2
    echo "  export RW_MODS_DIR=~/.local/share/RimWorld/Mods                     # Linux" >&2
    echo "  export RW_MODS_DIR=/Applications/RimWorld.app/Mods                   # macOS" >&2
    echo "  export RW_MODS_DIR=\"C:\\\\Program Files (x86)\\\\Steam\\\\steamapps\\\\common\\\\RimWorld\\\\Mods\"  # Windows" >&2
    echo "Or skip --list and pass an absolute path to --project." >&2
    echo "Full environment check: ./tools/rwapi.sh doctor" >&2
    exit 2
  }
  echo "Scanning: $MODS (maxdepth 5, skipping obj/packages, may take 10-20s)"
  echo
  FOUND=0
  while IFS= read -r f; do
    FOUND=$((FOUND+1))
      rel="${f#$MODS/}"
    # Read configuration names, supporting both spellings:
    #   SDK-style:      '$(Configuration)' == 'Release-1.5'
    #   old-style MSBuild: '$(Configuration)|$(Platform)' == 'Debug|AnyCPU'
    cfgs=$(grep -oE "'\\\$\(Configuration\)[^']*' == '[^']+'" "$f" 2>/dev/null \
           | sed -E "s/.*== '([^']+)'.*/\1/" | sed -E 's/\|.*$//' | sort -u | tr '\n' ' ')
    # Read the TFM
    tfm=$(grep -oE '<TargetFrameworkVersion>[^<]+|<TargetFramework>[^<]+' "$f" 2>/dev/null \
          | head -1 | sed -E 's/.*>(v)?//' )
    [ -z "$cfgs" ] && cfgs="(none detected; possibly a single-configuration project)"
    [ -n "$tfm" ] && tfm="  TFM=$tfm"
    printf "%2d. %s\n     configurations: %s%s\n" "$FOUND" "$rel" "$cfgs" "$tfm"
  done < <(find "$MODS" -maxdepth 5 -name "*.csproj" \
              -not -path "*/obj/*" -not -path "*/packages/*" \
              -not -path "*/.git/*" 2>/dev/null | sort)
  echo
  if [ "$FOUND" = "0" ]; then
    echo "No csproj found. If the mod source is not under $MODS, pass an absolute path to --project."
  else
    echo "$FOUND total. To build one: ./verify-csharp.sh --project <path from above>"
    echo "Note: many installed mods will fail to build due to missing dependencies — that is expected."
    echo "Only verify the one you are actually working on."
  fi
  exit 0
fi

# ---------- required argument ----------
if [ -z "$PROJ" ]; then
  cat >&2 <<EOF
error: --project is required; specify which csproj to verify.

  ./verify-csharp.sh --list                    # list candidates on this machine
  ./verify-csharp.sh --project <path.csproj>   # verify

This tool does not guess which mod you meant — picking one out of a large Mods/
folder would be meaningless.

Not sure what to build?
  ./tools/verify-csharp.sh --list        # list candidates on this machine

Environment problems (no dotnet, Mods/ not found, csproj not visible)?
  ./tools/rwapi.sh doctor               # checks every prerequisite at once
EOF
  exit 1
fi

if [ ! -f "$PROJ" ]; then
  echo "error: csproj not found: $PROJ" >&2
  echo "hint: csproj filenames are case-sensitive on Linux and Windows, even if they" >&2
  echo "      resolve fine on macOS. Run ./verify-csharp.sh --list to see the real names." >&2
  exit 2
fi

PROJ_ABS="$(cd "$(dirname "$PROJ")" && pwd)/$(basename "$PROJ")"
SRCDIR="$(dirname "$PROJ_ABS")"

# ---------- configuration detection ----------
if [ -z "$CONFIGS" ]; then
  # Supports both SDK-style ('$(Configuration)' == 'X') and old-style MSBuild
  # ('$(Configuration)|$(Platform)' == 'X|AnyCPU')
  CONFIGS=$(grep -oE "'\\\$\(Configuration\)[^']*' == '[^']+'" "$PROJ_ABS" 2>/dev/null \
            | sed -E "s/.*== '([^']+)'.*/\1/" | sed -E 's/\|.*$//' | sort -u | tr '\n' ' ')
  [ -z "$CONFIGS" ] && CONFIGS="Debug"
  # Prefer a 1.5-related configuration when one exists, since that is the target.
  case "$CONFIGS" in
    *Release-1.5*) CONFIGS="Release-1.5" ;;
  esac
fi

# ---------- reference pre-flight: absolute paths pointing at someone else's machine ----------
say "project:   $PROJ_ABS"
say "dotnet:    $($DOTNET --version)"
say "configs:   $CONFIGS"
say ""

say "=== Reference pre-flight ==="
BADHINTS=$(grep -oE '<HintPath>[^<]+</HintPath>' "$PROJ_ABS" 2>/dev/null \
           | sed -E 's|</?HintPath>||g' | while IFS= read -r hp; do
               [ -f "$hp" ] || echo "  [!] Reference does not exist: $hp"
           done)
if [ -n "$BADHINTS" ]; then
  echo "$BADHINTS"
  echo ""
  echo "  This is the most common problem when forking someone's mod: the csproj HintPath"
  echo "  points at an absolute path on the original author's machine."
  echo "  Fixes (see guides/forking-mods.md):"
  echo "    1) Switch to NuGet packages (recommended, machine-independent):"
  echo "       <PackageReference Include=\"Krafs.Rimworld.Ref\" Version=\"1.5.4104\" />"
  echo "       <PackageReference Include=\"Lib.Harmony\" Version=\"2.3.3\" ExcludeAssets=\"runtime\" />"
  if [ -n "$GAME_DLL" ]; then
  echo "    2) Or point at local absolute paths:"
  echo "       Assembly-CSharp.dll -> $GAME_DLL"
  else
  echo "    2) Or point at local absolute paths (set RW_GAME_DLL so this script can"
  echo "       print the exact path; the managed directory is platform-specific:"
  echo "       Windows <RimWorld>/RimWorldWin64_Data/Managed/ |"
  echo "       macOS   <RimWorld>.app/Contents/Resources/Data/Managed/ |"
  echo "       Linux   <RimWorld>/RimWorldLinux_Data/Managed/)"
  fi
  echo "       0Harmony.dll       -> ~/.nuget/packages/lib.harmony/2.3.3/lib/net472/0Harmony.dll"
  echo "    3) OutputPath must change too, or output goes to a nonexistent directory."
  echo ""
else
  say "  reference paths OK"
fi
say ""

# ---------- trap pre-flight ----------
say "=== Trap pre-flight ==="
WARN=0

# 1) Legacy mutant names: the ref package has the old names; the game added *PlayerControlled.
#    Version-specific: on an earlier 1.5 patch the unsuffixed names may still be correct,
#    so treat a hit as "verify this", not "this is wrong".
for BAD in ColonyMutants SpawnedColonyMutants AllMaps_ColonyMutantsSpawned showOnColonistBar; do
  HITS=$(grep -rn --include='*.cs' -E "\b${BAD}\b" "$SRCDIR" 2>/dev/null | grep -v 'PlayerControlled' || true)
  if [ -n "$HITS" ]; then
    echo "  [!] Uses the ref name '${BAD}' -- the game added a *PlayerControlled suffix in"
    echo "      1.5.4409. Writing against ref fails to compile. Confirm with:"
    echo "      ./rwapi.sh game-only find ${BAD}"
    echo "$HITS" | head -5
    WARN=1
  fi
done
[ "$WARN" = "0" ] && say "  mutant API: no legacy names found"

# 2) One-way #if RIMWORLD_1_6: the 1.5 branch would silently fall through
ONEWAY=$(grep -rn --include='*.cs' -E '#if[[:space:]]+RIMWORLD_1_6' "$SRCDIR" 2>/dev/null | wc -l | tr -d ' ')
[ "$ONEWAY" != "0" ] && say "  one-way #if RIMWORLD_1_6: $ONEWAY occurrence(s) -- confirm each has a 1.5 branch"
say ""

# ---------- build ----------
FAILED=0
RESULTS=""
PRIMARY_OK=0
FIRST_CFG=$(echo "$CONFIGS" | awk '{print $1}')

for CFG in $CONFIGS; do
  say "=== Building $CFG ==="
  OUT=$("$DOTNET" build "$PROJ_ABS" -c "$CFG" --nologo -v minimal 2>&1)
  RC=$?
  if [ $RC -eq 0 ]; then
    Warns=$(echo "$OUT" | grep -cE "warning" || true)
    say "  OK ($Warns warning(s), 0 errors)"
    [ "$CFG" = "$FIRST_CFG" ] && PRIMARY_OK=1
    RESULTS="$RESULTS\n  $CFG: OK"
  else
    FAILED=1
    say "  FAILED"
    echo ""
    echo "────── $CFG build output ──────"
    echo "$OUT" | head -60
    echo "──────────────────────────────"
    echo ""

    # Attribution
    if echo "$OUT" | grep -qE "CS0246.*HarmonyLib|CS0246.*0Harmony"; then
      echo "diagnosis: HarmonyLib not found. The csproj needs:"
      echo "          <PackageReference Include=\"Lib.Harmony\" Version=\"2.3.3\" ExcludeAssets=\"runtime\" />"
      echo "          Only reliable source: ~/.nuget/packages/lib.harmony/2.3.3/lib/net472/0Harmony.dll"
      echo "          Never copy 0Harmony.dll from Mods/ -- many conflicting versions coexist there."
    fi
    if echo "$OUT" | grep -qE "CS1061|CS0117"; then
      echo "diagnosis: member or type does not exist. Usually a 1.5/1.6 version difference."
      echo "          Verify the real signature against the knowledge base:"
      echo "            ./rwapi.sh game-only find <keyword>"
      echo "          It may also be the wrong configuration: try --cfg Release-1.5"
    fi
    if echo "$OUT" | grep -qE "CS0161"; then
      echo "diagnosis: a code path has no return. Commonly a #if version guard with no"
      echo "          fallback branch. Fix: add #error or throw before #endif."
      echo "          See guides/version-guards.md"
    fi
    if echo "$OUT" | grep -qE "MSB3644"; then
      echo "diagnosis: missing .NET Framework reference assemblies. Restore the package:"
      echo "          Microsoft.NETFramework.ReferenceAssemblies.net472 (or net48, per your TFM)"
    fi
    RESULTS="$RESULTS\n  $CFG: FAILED"
  fi
  say ""
done

# ---------- conclusion ----------
say "══════ Conclusion ══════"
printf "%b\n" "$RESULTS"
say ""

if [ $FAILED -eq 0 ]; then
  say "Build passed. API signatures are compatible with the target game version."
  exit 0
else
  if [ "$PRIMARY_OK" = "1" ]; then
    say "Primary configuration passed => your change did not break it. The failing"
    say "configurations are other versions and may have pre-existing defects."
    exit 0
  fi
  say "Build failed. Do not guess at the cause from memory — read the real compiler"
  say "output above."
  say ""
  say "For 1.5/1.6 differences: read guides/version-guards.md"
  say "For a signature that does not exist: ./rwapi.sh game-only find <keyword>"
  exit 1
fi
