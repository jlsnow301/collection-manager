#!/bin/bash
# decomp — 反编译任意 .NET 程序集，看真实源码（含 private/internal 成员）
#
# 为什么需要这个：rwapi 只导出 public/protected 成员。
# **"rwapi 查不到" 不等于 "游戏里没有"。**
# 真实案例：rwapi 报告 Verse.AI.Pawn_PathFollower 里没有 CostToMoveIntoCell，
# 我据此判断"该方法在 1.5 不存在、原模组无法移植"——错了。
# 它是 private static，ilspycmd 一查就在。签名和 1.6 完全一致。
#
# Harmony patch 经常要 patch private 方法（这是惯例，不是例外），
# 所以查不到 private 成员时必须换这个工具复核，不能下"不存在"的结论。
#
# 前置：需要 dotnet 全局工具 ilspycmd
#   /usr/local/share/dotnet/dotnet tool install -g ilspycmd
#
# 用法：
#   ./decomp.sh type <dll> <类型名>       反编译某个类型的完整源码
#   ./decomp.sh find <dll> <关键字>        在反编译后的源码里搜（含 private）
#   ./decomp.sh patchable <dll> <类型名> <方法名>   Harmony patch 目标体检
#   ./decomp.sh install                   提示如何安装 ilspycmd

set -uo pipefail

DOTNET="${RW_DOTNET:-/usr/local/share/dotnet/dotnet}"

# 定位 ilspycmd：优先 PATH，其次 dotnet 全局工具目录
find_ilspy() {
  if command -v ilspycmd >/dev/null 2>&1; then
    command -v ilspycmd; return 0
  fi
  local store="$HOME/.dotnet/tools/.store/ilspycmd"
  if [ -d "$store" ]; then
    find "$store" -name "ilspycmd.dll" 2>/dev/null | sort -V | tail -1; return 0
  fi
  # 某些安装把 dll 直接放~/.dotnet/tools/
  if [ -f "$HOME/.dotnet/tools/ilspycmd.dll" ]; then
    echo "$HOME/.dotnet/tools/ilspycmd.dll"; return 0
  fi
  return 1
}

install_hint() {
  cat >&2 <<'EOF'
错误: 找不到 ilspycmd。

本工具用于查 private/internal 成员—— rwapi 只导出 public/protected，
"查不到"不等于"不存在"。Harmony patch 常要 patch private 方法，所以这个缺口必须补上。

安装:
  /usr/local/share/dotnet/dotnet tool install -g ilspycmd

装完重新运行即可。
EOF
  exit 2
}

case "${1:-}" in
  install)
    echo "运行: $DOTNET tool install -g ilspycmd"
    echo "若 dotnet 不在 PATH，用绝对路径（如上）。"
    exit 0 ;;
  -h|--help|"")
    sed -n '2,30p' "$0"; exit 0 ;;
esac

ILSPY="$(find_ilspy)" || install_hint

case "${1:-}" in
  type)
    DLL="${2:-}"; TYPE="${3:-}"
    [ -z "$DLL" ] || [ -z "$TYPE" ] && { echo "用法: decomp.sh type <dll> <类型名>" >&2; exit 1; }
    [ -f "$DLL" ] || { echo "DLL 不存在: $DLL" >&2; exit 2; }
    exec "$DOTNET" "$ILSPY" -t "$TYPE" "$DLL" ;;
  members)
    DLL="${2:-}"; TYPE="${3:-}"
    [ -z "$DLL" ] || [ -z "$TYPE" ] && { echo "用法: decomp.sh members <dll> <类型名>" >&2; exit 1; }
    [ -f "$DLL" ] || { echo "DLL 不存在: $DLL" >&2; exit 2; }
    exec "$DOTNET" "$ILSPY" -t "$TYPE" "$DLL" 2>/dev/null ;;
  # patchable 专门回答"Harmony 能不能 patch 这个方法"——
  # 这是 fork 别人模组时最高频的疑问，而且 rwapi 答不了（它看不见 private）。
  patchable)
    DLL="${2:-}"; TYPE="${3:-}"; METH="${4:-}"
    [ -z "$DLL" ] || [ -z "$TYPE" ] || [ -z "$METH" ] && {
      echo "用法: decomp.sh patchable <dll> <类型名> <方法名>" >&2
      echo "示例: decomp.sh patchable \"\$RW_GAME_DLL\" Verse.AI.Pawn_PathFollower CostToMoveIntoCell" >&2
      exit 1; }
    [ -f "$DLL" ] || { echo "DLL 不存在: $DLL" >&2; exit 2; }
    SRC=$("$DOTNET" "$ILSPY" -t "$TYPE" "$DLL" 2>/dev/null)
    if [ -z "$SRC" ]; then
      echo "❌ 类型不存在: $TYPE"
      echo "   注意 Verse.AI.PathFinder 在 1.5 是 Verse.AI.PathFinder，1.6 才移到 Verse。"
      exit 1
    fi
    echo "=== $TYPE 里所有名为 $METH 的重载 ==="
    echo "$SRC" | grep -nE "(public|private|protected|internal).*[[:space:]]${METH}[[:space:]]*\(" \
      | sed 's/^/  /' || true
    CNT=$(echo "$SRC" | grep -cE "(public|private|protected|internal).*[[:space:]]${METH}[[:space:]]*\(" || true)
    if [ "$CNT" = "0" ]; then
      echo
      echo "❌ 名为 '$METH' 的成员不存在。"
      echo "   建议: ./tools/decomp.sh type \"$DLL\" \"$TYPE\"  看全部成员"
      exit 1
    fi
    echo
    echo "✅ 找到 $CNT 个重载。Harmony 的字符串目标方法名会patch 全部重载；"
    echo "   若只想 patch 其中一个，必须用 [HarmonyPatch(typeof(T), \"name\", new Type[]{...})] 指定参数类型。" ;;
  find)
    DLL="${2:-}"; KW="${3:-}"
    [ -z "$DLL" ] || [ -z "$KW" ] && { echo "用法: decomp.sh find <dll> <关键字>" >&2; exit 1; }
    [ -f "$DLL" ] || { echo "DLL 不存在: $DLL" >&2; exit 2; }
    TMP=$(mktemp -d)
    "$DOTNET" "$ILSPY" -o "$TMP" -p "$DLL" >/dev/null 2>&1
    echo "--- 在 $(find "$TMP" -name '*.cs' | wc -l | tr -d ' ') 个源文件中搜 '$KW' ---"
    grep -rn --include='*.cs' -F "$KW" "$TMP" 2>/dev/null | head -60
    rm -rf "$TMP" ;;
  *)
    echo "未知命令: $1" >&2
    sed -n '2,30p' "$0"; exit 1 ;;
esac
