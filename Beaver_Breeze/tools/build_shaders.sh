#!/usr/bin/env bash
# Rebuilds the compute-shader bundles (mod/Shaders/beaverbreeze_shaders_win and _mac) with the Unity
# version the game uses. Run from Git Bash after changing unity/Assets/BeaverBreeze/*.compute, then
# `dotnet build src/BeaverBreeze` deploys them with the mod. Override the editor path with UNITY_EXE.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
unity="${UNITY_EXE:-/c/Program Files/Unity/Hub/Editor/6000.5.11f1/Editor/Unity.exe}"
log="$root/unity/Logs/build_shaders.log"
mkdir -p "$root/unity/Logs"
"$unity" -batchmode -quit -nographics -projectPath "$(cygpath -w "$root/unity")" \
  -executeMethod BeaverBreeze.Editor.BuildShaderBundles.Build -logFile "$(cygpath -w "$log")" || {
  echo "Unity build failed, see $log"; exit 1; }
grep -E "Shader (error|warning)|\[BeaverBreeze\]|not supported" "$log" | sort -u || true
