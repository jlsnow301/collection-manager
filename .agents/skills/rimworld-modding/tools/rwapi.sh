#!/bin/bash
# rwapi — unified entry point for the RimWorld API query tool
#
# Why this exists: AI agents often run commands in a sandboxed or non-interactive
# shell where PATH is unreliable, so `dotnet` may not be resolvable. This script
# therefore resolves paths from environment variables, with auto-detection as a
# fallback, and the caller does not have to care about the environment.
#
# Usage:
#   ./rwapi.sh type Verse.Pawn                # print the full API of a type
#   ./rwapi.sh find GrowthSeason              # search type/member names
#   ./rwapi.sh ref-only type Verse.Map        # query only the compile reference
#   ./rwapi.sh game-only find Mutant          # query only the game assembly (runtime truth)
#   ./rwapi.sh diff                           # all differences: ref vs game
#   ./rwapi.sh stats
#   ./rwapi.sh rebuild                        # re-export the markdown corpus
#
# Environment:
#   RW_DOTNET    path to the dotnet executable   (default: `dotnet` from PATH)
#   RW_RIMWORLD  path to the RimWorld install    (used to auto-detect the game DLL)
#   RW_GAME_DLL  path to the game's Assembly-CSharp.dll
#   RW_REF_DLL   path to Krafs.Rimworld.Ref's Assembly-CSharp.dll

set -uo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJ="$HERE/rwapi"
DLL="$PROJ/bin/Release/net10.0/rwapi.dll"
KB="$(cd "$HERE/.." && pwd)"

# ---------- dotnet resolution ----------
# RW_DOTNET wins. Otherwise use `dotnet` from PATH, then try the well-known
# per-platform install locations. See README.md for the full table.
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

# ---------- game assembly resolution ----------
# Managed directory layout is platform-specific:
#   Windows: <RimWorld>/RimWorldWin64_Data/Managed/
#   macOS:   <RimWorld>.app/Contents/Resources/Data/Managed/   (game is inside a .app bundle)
#   Linux:   <RimWorld>/RimWorldLinux_Data/Managed/
detect_game_dll() {
  local root="$1"
  [ -d "$root" ] || return 1
  local c
  for c in "$root/RimWorldWin64_Data/Managed/Assembly-CSharp.dll" \
           "$root/Contents/Resources/Data/Managed/Assembly-CSharp.dll" \
           "$root/RimWorldLinux_Data/Managed/Assembly-CSharp.dll" \
           "$root/RimWorld_Data/Managed/Assembly-CSharp.dll"; do
    [ -f "$c" ] && { echo "$c"; return 0; }
  done
  return 1
}

resolve_game_dll() {
  if [ -n "${RW_GAME_DLL:-}" ]; then echo "$RW_GAME_DLL"; return 0; fi
  if [ -n "${RW_RIMWORLD:-}" ]; then detect_game_dll "$RW_RIMWORLD" && return 0; fi
  # Last resort: ask the game itself, via its default Steam/GOG locations.
  local c
  for root in "$HOME/.local/share/RimWorld" \
              "/Applications/RimWorld.app" \
              "/c/Program Files (x86)/Steam/steamapps/common/RimWorld" \
              "/c/Program Files/Steam/steamapps/common/RimWorld"; do
    if detect_game_dll "$root" >/dev/null 2>&1; then detect_game_dll "$root"; return 0; fi
  done
  return 1
}

# ---------- compile reference resolution ----------
# The ref package is a NuGet package, so its assembly lives in the package cache.
resolve_ref_dll() {
  if [ -n "${RW_REF_DLL:-}" ]; then echo "$RW_REF_DLL"; return 0; fi
  local base="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
  # Pick the highest available 1.5.x version.
  local d
  d=$(ls -d "$base"/krafs.rimworld.ref/1.5.* 2>/dev/null | sort -V | tail -1)
  if [ -n "$d" ] && [ -f "$d/ref/net472/Assembly-CSharp.dll" ]; then
    echo "$d/ref/net472/Assembly-CSharp.dll"; return 0
  fi
  # Fall back to any version layout present.
  d=$(ls -d "$base"/krafs.rimworld.ref/* 2>/dev/null | sort -V | tail -1)
  if [ -n "$d" ]; then
    local c
    for c in "$d"/ref/*/Assembly-CSharp.dll "$d"/lib/*/Assembly-CSharp.dll; do
      [ -f "$c" ] && { echo "$c"; return 0; }
    done
  fi
  return 1
}

# Print the path the user must fix, or exit. These run on demand so that, say,
# `game-only` never requires the ref package to be present.
die_dotnet() {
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

die_ref() {
  cat >&2 <<'EOF'
error: could not locate Krafs.Rimworld.Ref's Assembly-CSharp.dll.

Looked in the NuGet package cache. Either restore the package:
  dotnet restore <some csproj that references it>
or point RW_REF_DLL at the assembly directly:
  export RW_REF_DLL=<path>/krafs.rimworld.ref/<version>/ref/net472/Assembly-CSharp.dll
EOF
  exit 2
}

die_game() {
  cat >&2 <<'EOF'
error: could not locate the game's Assembly-CSharp.dll.

Set RW_RIMWORLD to your RimWorld install and the managed directory will be
detected per platform:
  export RW_RIMWORLD=/Applications/RimWorld.app            # macOS (.app bundle)
  export RW_RIMWORLD="C:\Program Files\RimWorld"          # Windows
  export RW_RIMWORLD=~/.local/share/RimWorld              # Linux

Or set RW_GAME_DLL directly. The managed directory is:
  Windows: <RimWorld>/RimWorldWin64_Data/Managed/
  macOS:   <RimWorld>.app/Contents/Resources/Data/Managed/
  Linux:   <RimWorld>/RimWorldLinux_Data/Managed/
EOF
  exit 2
}

# ---------- doctor: report every missing prerequisite at once ----------
# The die_* helpers above exit on the first problem, which forces the user to
# re-run once per missing dependency. `doctor` collects all of them in one go.
run_doctor() {
  local ok=0
  echo "=== rimworld-modding environment check ==="
  echo

  if command -v dotnet >/dev/null 2>&1 || [ -n "${RW_DOTNET:-}" ]; then
    local dn; dn="$(resolve_dotnet 2>/dev/null || true)"
    if [ -n "$dn" ]; then
      echo "  [ok]      dotnet        $dn ($("$dn" --version 2>/dev/null | head -1))"
    else
      echo "  [MISSING] dotnet        set RW_DOTNET, or install the .NET SDK"
      ok=1
    fi
  else
    echo "  [MISSING] dotnet        not on PATH; set RW_DOTNET=/path/to/dotnet"
    ok=1
  fi

  local gd; gd="$(resolve_game_dll 2>/dev/null || true)"
  if [ -n "$gd" ] && [ -f "$gd" ]; then
    echo "  [ok]      game assembly $gd"
  else
    echo "  [MISSING] RimWorld      no Assembly-CSharp.dll found."
    echo "                       Set RW_RIMWORLD to your install, e.g."
    echo "                         /Applications/RimWorld.app   (macOS)"
    echo "                         C:\\Program Files\\RimWorld      (Windows)"
    echo "                         ~/.local/share/RimWorld      (Linux)"
    ok=1
  fi

  local rd; rd="$(resolve_ref_dll 2>/dev/null || true)"
  if [ -n "$rd" ] && [ -f "$rd" ]; then
    echo "  [ok]      ref assembly  $rd"
  else
    echo "  [MISSING] Krafs.Rimworld.Ref  NuGet package not in the local cache."
    echo "                       Fetch it with:"
    echo "                        dotnet tool / or: nuget install Krafs.Rimworld.Ref -Version 1.5.4104"
    ok=1
  fi

  if [ -f "$DLL" ]; then
    echo "  [ok]      extractor     built"
  else
    echo "  [note]    extractor     will be built on first use"
  fi

  if command -v ilspycmd >/dev/null 2>&1 || [ -d "$HOME/.dotnet/tools/.store/ilspycmd" ]; then
    echo "  [ok]      ilspycmd      found (decomp.sh will work)"
  else
    echo "  [note]    ilspycmd      not installed -- decomp.sh needs it:"
    echo "                         dotnet tool install -g ilspycmd"
    echo "                       rwapi.sh works without it, but cannot see private members."
  fi

  echo
  if [ "$ok" = "0" ]; then
    echo "All required prerequisites present. Run ./tools/rwapi.sh rebuild"
    return 0
  fi
  echo "Some prerequisites are missing (see above). Everything else works; only"
  echo "the missing pieces are affected."
  return 1
}

DOTNET="$(resolve_dotnet)" || die_dotnet

# Build the extractor on first use.
if [ ! -f "$DLL" ]; then
  echo "[rwapi] first run, building the extractor..." >&2
  # -v q alone still prints restore progress; /tl:off disables the timeline and
  # stdout is dropped so a first run is not buried in build noise. Only errors
  # (stderr) survive, which is what the user actually needs to see.
  if ! (cd "$PROJ" && "$DOTNET" build -c Release -v q --nologo /tl:off >/dev/null); then
    echo "extractor build failed; the error above is from dotnet" >&2
    exit 2
  fi
fi

# The extractor is built above, so `doctor` now reports on a ready state. Run it
# before anything that needs the assemblies, so a fresh clone learns everything
# that is missing in one pass instead of one failure per prerequisite.
if [ "${1:-}" = "rebuild" ]; then
  run_doctor || true
  echo
fi

case "${1:-}" in
  ref-only)
    shift; REF_DLL="$(resolve_ref_dll)" || die_ref
    exec "$DOTNET" "$DLL" find "$REF_DLL" "${@:2}" ;;
  game-only)
    shift; GAME_DLL="$(resolve_game_dll)" || die_game
    if [ "${1:-}" = "type" ]; then shift; exec "$DOTNET" "$DLL" type "$GAME_DLL" "${@:1}"; fi
    if [ "${1:-}" = "stats" ]; then shift; exec "$DOTNET" "$DLL" stats "$GAME_DLL" "${@:1}"; fi
    exec "$DOTNET" "$DLL" find "$GAME_DLL" "${@:1}" ;;
  # --dll <path> queries any other assembly (your own mod DLL, a fork's build output,
  # a different game version). This is necessary: querying only RimWorld itself is not
  # enough, because modifying someone else's mod often means comparing old and new builds.
  # Usage: ./rwapi.sh --dll /path/to/Mod.dll type Some.Namespace.Type
  --dll)
    TARGET_DLL="$2"; shift 2
    case "${1:-}" in
      type)  shift; exec "$DOTNET" "$DLL" type  "$TARGET_DLL" "$@" ;;
      find)  shift; exec "$DOTNET" "$DLL" find  "$TARGET_DLL" "$@" ;;
      stats) shift; exec "$DOTNET" "$DLL" stats "$TARGET_DLL" "$@" ;;
      *) echo "--dll must be followed by type|find|stats, got: ${1:-(none)}" >&2; exit 1 ;;
    esac ;;
  # $REF_DLL is always passed explicitly rather than relying on an "omitted argument"
  # convention: bash's `shift` + "$@" drops empty arguments, and the C# side cannot tell
  # "empty dll" from "no dll given".
  type)  shift; REF_DLL="$(resolve_ref_dll)" || die_ref; exec "$DOTNET" "$DLL" type  "$REF_DLL" "$@" ;;
  find)  shift; REF_DLL="$(resolve_ref_dll)" || die_ref; exec "$DOTNET" "$DLL" find  "$REF_DLL" "$@" ;;
  stats) shift; REF_DLL="$(resolve_ref_dll)" || die_ref; exec "$DOTNET" "$DLL" stats "$REF_DLL" "$@" ;;
  diff)
    REF_DLL="$(resolve_ref_dll)" || die_ref
    GAME_DLL="$(resolve_game_dll)" || die_game
    echo "A = compile reference  Krafs.Rimworld.Ref  (what the csproj compiles against)"
    echo "B = runtime truth     the game assembly  (what actually runs from Mods/)"
    echo
    exec "$DOTNET" "$DLL" diff "$REF_DLL" "$GAME_DLL" ;;
  doctor)
    run_doctor; exit $? ;;
  rebuild)
    REF_DLL="$(resolve_ref_dll)" || die_ref
    GAME_DLL="$(resolve_game_dll)" || die_game
    echo "[1/2] exporting compile-reference API (ref)..."
    "$DOTNET" "$DLL" dump "$REF_DLL" "$KB/api/ref" --ref || exit 1
    echo
    echo "[2/2] exporting runtime-truth API (game)..."
    "$DOTNET" "$DLL" dump "$GAME_DLL" "$KB/api/game" || exit 1
    echo
    echo "Done. Indexes: api/ref/INDEX.md and api/game/INDEX.md" ;;
  *)
    cat <<'EOF'
rwapi — RimWorld API query tool

  type  <TypeName>            print a type's full API (fields/properties/methods, with parameter names)
  find  <keyword> [limit]     search type and member names, print located results
  ref-only   <subcommand>     query only the compile reference
  game-only  <subcommand>     query only the game assembly (runtime truth)
  diff                       list all API differences: ref vs game
  stats                      statistics
  rebuild                    re-export the markdown corpus into api/

Queries default to ref (the signatures that compile). If you suspect a known ref
defect, re-check with game-only.
EOF
    exit 1 ;;
esac
