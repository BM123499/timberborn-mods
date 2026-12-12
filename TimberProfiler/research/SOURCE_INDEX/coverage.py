"""Export per-assembly classification and compact index census. Standard library only."""
import argparse
import csv
import hashlib
import sqlite3
from pathlib import Path

DIRECT = {}


def classify_group(reason, *assemblies):
    for assembly in assemblies:
        if assembly in DIRECT:
            raise ValueError(f"Duplicate classification: {assembly}")
        DIRECT[assembly] = reason


classify_group("Scheduler and lifecycle source, selective installed IL or directly traced phase/registry behavior.",
    "TickSystem", "SingletonSystem", "BaseComponentSystem", "EntitySystem", "TimeSystem",
    "Multithreading", "MultithreadingAnalysis", "MultithreadingAnalysisUI", "TickSystemUI", "Physics")
classify_group("Runtime scheduling, simulation/render execution or workload counters checked in source.",
    "WaterSystem", "SoilMoistureSystem", "SoilContaminationSystem", "WaterSystemRendering",
    "WaterSystemRenderingUI", "TerrainSystemRendering", "Timbermesh", "TimbermeshAnimations",
    "Rendering", "SelectionSystem", "PrefabOptimization", "GraphicsQualitySystem", "Automation", "AutomationUI",
    "Navigation", "NavigationUI", "BehaviorSystem", "WorkSystem", "MechanicalSystem")
classify_group("Existing timers, diagnostics, sampling reset and observer side effects checked in source.",
    "Metrics", "Benchmarking", "BenchmarkingUI", "Diagnostics", "DiagnosticsUI", "Debugging", "DebuggingUI",
    "Console", "Analytics", "ErrorReporting", "TimeSystemUI", "ScreenSystem", "ApplicationSettingsSystem",
    "GameSaveRepositorySystemUI")
classify_group("Mod ownership, lifecycle, incident timing or dispatch contracts traced in source.",
    "Modding", "ModManagerScene", "ModManagerSceneUI", "ModdingAssets", "ModdingUI", "AssetSystem",
    "GameStartup", "GameScene", "GameSceneLoading", "BlueprintSystem", "TemplateSystem", "TemplateInstantiation",
    "RootProviders", "Common", "WorldPersistence", "WorldSerialization", "ThumbnailCapturing", "TextureOperations",
    "InputSystem", "CoreUI", "SceneLoading", "GameSaveRuntimeSystem", "SaveSystem", "Autosaving",
    "ScreenCapturing", "HttpApiSystem")
classify_group("Decompiled community samples checked for runtime patches, ownership, workers or optional timings.",
    "mods/AdvancedAutomation", "mods/SmartPower")

IRRELEVANT_PREFIXES = ("SteamStore", "SteamOverlay", "WebNavigation", "SteamAchievement", "Achievement")
DEFERRED_PREFIXES = ("MapEditor", "MainMenu", "SteamWorkshop", "Intro", "TitleScreen")
DEFERRED_EXACT = {"TimbermeshDTO", "TimbermeshEditorTools"}


def classify(assembly):
    if assembly in DIRECT:
        return "directly investigated", DIRECT[assembly]
    if assembly.startswith(IRRELEVANT_PREFIXES):
        return "irrelevant", "Outside this colony instrumentation pass; indexed for future incident reviews."
    if assembly.startswith(DEFERRED_PREFIXES) or assembly in DEFERRED_EXACT:
        return "deferred", "Context-specific, framework data, or second community sample; indexed for a focused later review."
    return "automatically indexed", "Roslyn, dependencies and signal queries completed; no manual runtime contract claimed."


def main(database: Path, dest: Path):
    with sqlite3.connect(database.resolve().as_uri() + "?mode=ro", uri=True) as db:
        db.row_factory = sqlite3.Row
        paths = set()
        with dest.open("w", newline="", encoding="utf-8") as stream:
            writer = csv.writer(stream)
            writer.writerow(("assembly", "source_project", "origin", "classification", "reason",
                 "files", "csharp_source", "generated", "syntax_issues", "managed_reference"))
            for item in db.execute("""
                WITH totals AS (
                  SELECT assembly, count(*) AS files, sum(role='source') AS code,
                         sum(role='generated') AS generated FROM files GROUP BY assembly
                ), problems AS (
                  SELECT f.assembly, count(*) AS syntax_issues FROM files f
                  JOIN issues i ON f.path=i.key WHERE i.scope='syntax' GROUP BY f.assembly
                )
                SELECT a.*, coalesce(files,0) AS files,coalesce(code,0) AS code,
                       coalesce(generated,0) AS generated,coalesce(syntax_issues,0) AS syntax_issues
                FROM assemblies a LEFT JOIN totals t ON t.assembly=a.id
                LEFT JOIN problems p ON p.assembly=a.id ORDER BY a.id COLLATE NOCASE, a.id
            """):
                paths.add(item["id"])
                status, why = classify(item["id"])
                writer.writerow((item["name"], item["id"], item["origin"], status, why,
                    item["files"], item["code"], item["generated"], item["syntax_issues"], item["metadata"]))
            for row in db.execute("""
                SELECT m.name FROM metadata_assemblies m
                WHERE NOT EXISTS(SELECT 1 FROM assemblies a WHERE a.name=m.name) ORDER BY lower(m.name)
            """):
                writer.writerow((row["name"], "", "binary-only", "deferred",
                    "Metadata dependency or engine binding reference; no source project in this corpus.", 0, 0, 0, 0, 1))
        if missing := DIRECT.keys() - paths:
            raise RuntimeError(f"Coverage list names missing projects: {sorted(missing)}")
        fingerprint = hashlib.sha256()
        for path, sha in db.execute("SELECT path, sha256 FROM files ORDER BY path"):
            fingerprint.update(f"{path}\t{sha}\n".encode("utf-8"))
        print(f"Source identity (SHA256 of sorted path<TAB>hash<LF>): {fingerprint.hexdigest()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("database", type=Path)
    parser.add_argument("out", type=Path)
    args = parser.parse_args()
    main(args.database, args.out)
