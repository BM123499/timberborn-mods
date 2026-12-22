-- Run against decompressed corpus.sqlite with sqlite3 -readonly.
.headers on
.mode column

-- Inventory and diagnostics. Paths are relative to the corpus root.
SELECT origin, count(*) AS project_folders, count(DISTINCT name) AS distinct_names
FROM assemblies GROUP BY origin;
SELECT state, role, semantic, count(*) AS files FROM files GROUP BY 1, 2, 3;
SELECT * FROM issues ORDER BY scope, key, line;
SELECT status, count(*) AS sites FROM edges GROUP BY status ORDER BY 2 DESC;

-- Direct dependencies and binary cross-check for the scheduling cluster.
SELECT a.name, d.target, d.kind,
  EXISTS (SELECT 1 FROM metadata_dependencies m WHERE m.assembly=a.name AND m.target=d.target) AS in_binary
FROM dependencies d JOIN assemblies a ON a.id=d.assembly
WHERE d.assembly IN ('TickSystem','Multithreading','MultithreadingAnalysis')
ORDER BY a.name, d.target;

-- Concrete callers where Roslyn resolved the call to the named method.
SELECT e.file, e.line, caller.signature AS caller, e.display AS target
FROM edges e LEFT JOIN symbols caller ON caller.id=e.origin AND caller.file=e.file
WHERE e.target='Timberborn.Multithreading|M:Timberborn.Multithreading.Parallelizer.ExecuteTask(Timberborn.Multithreading.IScheduledTask)'
ORDER BY e.file, e.line LIMIT 30;

-- A virtual or interface call binds to a declared contract; use the implementation view separately.
SELECT assembly, file, line, runtime_type, implementation
FROM lifecycle_implementations
WHERE interface_member LIKE '%IParallelizer%Task.Run%'
ORDER BY assembly, file;

-- Existing instrumentation fingerprints, including both decompiled mods.
SELECT assembly, file, line, family, term FROM signals
WHERE family IN ('unity_profiling','alloc_gc')
   OR (family='timing' AND term IN ('Stopwatch','GetTimestamp','ElapsedTicks','ElapsedMilliseconds'))
ORDER BY assembly, file, line;

-- DI binding and registry discovery in one domain.
SELECT file,line,term FROM signals
WHERE family IN ('di','registration_dispatch') AND assembly IN ('SingletonSystem','ModManagerScene','BaseComponentSystem')
ORDER BY file,line LIMIT 35;

-- Semantic event subscriptions and method groups. Rows are independent sites, not runtime counts.
SELECT file,line,kind,spelling,display FROM edges
WHERE kind IN ('event_add','event_remove','delegate_invoke','method_group')
AND assembly IN ('GameScene','GameSaveRuntimeSystem','MultithreadingAnalysisUI')
ORDER BY file,line LIMIT 35;
