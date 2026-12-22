"""Compare wheel lookup sizes with isolated Release builds. Run from the repository root."""
import argparse
import csv
import os
from pathlib import Path
import re
import shutil
import statistics
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
CHECKS = ROOT / "tests/BeaverCurrents.GameAssemblyChecks"
RUNNER = "BeaverCurrents.GameAssemblyChecks.dll"
OUT = ROOT / "tools/out"
OUT.mkdir(exist_ok=True)


def build(path):
    subprocess.run(["dotnet", "build", path, "-c", "Release", "-p:Deploy=false",
                    "-p:NuGetAudit=false", "-v:q"], check=True)


def variants(folder):
    build(CHECKS)
    src = folder / "BeaverCurrents"
    shutil.copytree(ROOT / "src/BeaverCurrents", src, ignore=shutil.ignore_patterns("bin", "obj"))
    wheel = src / "Water/WheelDragMap.cs"
    original = wheel.read_text(encoding="utf-8")
    builds = {}
    for shift in range(2, 7):
        variant, matches = re.subn(r"const int BlockShift = \d+;", f"const int BlockShift = {shift};", original)
        if matches != 1:
            raise RuntimeError("Missing unique BlockShift constant")
        wheel.write_text(variant, encoding="utf-8")
        build(src)
        dest = folder / str(1 << shift)
        shutil.copytree(CHECKS / "bin/Release/net10.0", dest)
        shutil.copy2(src / "bin/Release/netstandard2.1/BeaverCurrents.dll", dest)
        builds[1 << shift] = dest / RUNNER
    return builds


def compare(builds, mode, runs):
    samples, reference = {}, {}
    env = dict(os.environ, DOTNET_TieredCompilation="0")
    keys = list(builds)
    for n in range(runs):
        for group in keys[n % len(keys):] + keys[:n % len(keys)]:
            print(f"{mode} pass {n+1}, build {group}", flush=True)
            output = subprocess.check_output(["dotnet", builds[group], mode], text=True, env=env)
            seen = set()
            for line in output.splitlines():
                if not line.startswith("result,"):
                    continue
                _, case, side, calls, ns, checksum, peak = line.split(",")
                key = (case, side)
                if key in seen or reference.setdefault(key, (calls, checksum)) != (calls, checksum):
                    raise RuntimeError(f"Output mismatch for {group}, {key}")
                seen.add(key)
                samples.setdefault((group, case, side), []).append((float(ns), int(peak)))
            if len(seen) != (18 if mode == "--groups" else 9) or seen != set(reference):
                raise RuntimeError("Incomplete benchmark")
    path = OUT / (mode[2:] + ".csv")
    with path.open("w", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(["build", "case", "side", "calls", "hash", "median_ns", "max_bytes",
                         *[f"run{i+1}_ns" for i in range(runs)]])
        for (group, case, side), values in samples.items():
            times, peaks = zip(*values)
            writer.writerow([group, case, side, *reference[case, side], statistics.median(times),
                             max(peaks), *times])
    print(path)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scale-baseline", type=Path, help="Compare map scaling against this BeaverCurrents.dll instead")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=OUT) as folder:
        if args.scale_baseline:
            # Copy the baseline before rebuilding, even when it lives in the build directory.
            baseline = Path(folder) / "BeaverCurrents.dll"
            shutil.copy2(args.scale_baseline, baseline)
            build(CHECKS)
            current = CHECKS / "bin/Release/net10.0"
            previous = Path(folder) / "previous"
            shutil.copytree(current, previous)
            shutil.copy2(baseline, previous)
            compare({"previous": previous / RUNNER, "current": current / RUNNER}, "--scale", 4)
        else:
            compare(variants(Path(folder)), "--groups", 5)
