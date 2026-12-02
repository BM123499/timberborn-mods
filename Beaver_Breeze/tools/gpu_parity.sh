#!/usr/bin/env bash
# GPU vs CPU parity check: copies the shared simulation code (src/BeaverBreeze/Core/AirFlow, WindGrid,
# the GPU driver) and tools/gpu_parity/GpuParity.cs into the Unity project (git-ignored folder), runs
# the check in the editor with a real graphics device, prints the result and removes the copies.
set -uo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
unity="${UNITY_EXE:-/c/Program Files/Unity/Hub/Editor/6000.5.11f1/Editor/Unity.exe}"
dest="$root/unity/Assets/Editor/Parity"
log="$root/unity/Logs/gpu_parity.log"
rm -rf "$dest"
mkdir -p "$dest" "$root/unity/Logs"
src="$root/src/BeaverBreeze"
cp "$src/Core/"*.cs "$dest/"
cp "$src/Core/AirFlow/"*.cs "$dest/"
cp "$src/Gpu/GpuAirFlow.cs" "$src/Diagnostics/BreezePerf.cs" "$dest/"
cp "$root/tools/gpu_parity/GpuParity.cs" "$dest/"
"$unity" -batchmode -projectPath "$(cygpath -w "$root/unity")" \
  -executeMethod BeaverBreeze.Editor.GpuParity.Run -logFile "$(cygpath -w "$log")"
code=$?
rm -rf "$dest" "$dest.meta"
grep -E "\[Parity\]|error CS" "$log" | sort -u
exit $code
