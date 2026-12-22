# Timberborn source index

This is a research snapshot for Timber Profiler. It contains locations, declarations, dependency metadata and static relationships. It does not contain copies of the decompiled C# files.

## Query the snapshot

Extract [corpus.sqlite.gz](corpus.sqlite.gz) to a scratch directory or leave the extracted database in this folder. Python and the SQLite CLI are sufficient.

```powershell
python -c "import gzip,shutil; a=gzip.open('corpus.sqlite.gz','rb'); b=open('corpus.sqlite','xb'); shutil.copyfileobj(a,b); b.close(); a.close()"
Get-Content -Raw queries.sql | sqlite3 -readonly corpus.sqlite
```

[queries.sql](queries.sql) contains runnable examples for dependencies, callers, lifecycle implementations, event subscriptions, diagnostic signals, and parser issues. [assembly-coverage.csv](assembly-coverage.csv) is the complete assembly classification. The archive is approximately 13.5 MB and expands to approximately 139 MB.

## Rebuild against a different corpus

Build in a scratch copy of this folder if the repository must stay read-only. Requires .NET 10 SDK, Python 3.10+, and optionally SQLite CLI. Roslyn is referenced from the installed SDK, with no NuGet dependency. Pass the game's managed DLL directory first, then optional dependency directories in priority order. Omit all DLL directories for a syntax-only run.

```powershell
dotnet build .\SourceIndexer.csproj -c Release
dotnet .\bin\Release\net10.0\SourceIndexer.dll $corpus $ndjson $managed $harmony $modSettings
python .\load_index.py $ndjson $database
python .\coverage.py $database $coverageCsv
python -m gzip $database
```

In the supplied snapshot, reference input 1 is Timberborn_Data/Managed, input 2 is the Harmony Workshop folder 3284904751, and input 3 is Mod Settings 3283831040/version-1.1/Scripts. [coverage.py](coverage.py) intentionally errors if a manually classified project is missing. Update its explicit classifications when applying it to a materially different corpus. The loader refuses to overwrite a database.

## Schema and interpretation

| Table or view | Contents |
|---|---|
| `assemblies`, `files` | Project folder ID, assembly name, source origin, metadata availability, individual source path, SHA-256, role and indexing state. |
| `dependencies`, `metadata_assemblies`, `metadata_dependencies` | Declared project references and installed PE AssemblyRefs with version and MVID provenance. Transitive inclusion on an edge does not prove use. |
| `namespaces`, `symbols` | Namespace locations, typed declarations, callable bodies, lambda and local-function anchors, signatures, parents, and source coordinates. |
| `relations`, `lifecycle_implementations` | Explicit bases/interfaces, inherited interface closure, virtual overrides, and interface-member-to-implementation identities. |
| `edges`, `unresolved_edges` | Resolved call, construction, delegate invocation, method-group and event subscription sites. Unresolved sites retain file/line, syntax and any Roslyn candidate set. |
| `signals`, `execution_evidence` | Case-sensitive line-level discovery signals for timing, diagnostics, synchronization, tasks, dependency injection, workload and dispatch. Verify each hit in source. |
| `issues` | Read, project, syntax or index errors reported by the scanner. |

Join an edge's `target` with a symbol's `id`. IDs usually follow `assembly simple name|Roslyn documentation ID`. `origin` is the nearest indexed source declaration at the callsite. Source-local anonymous and local function identities use a source path and span when needed. For duplicated source projects a single canonical ID can join multiple source locations. Filter by project ID and check installed IL where the variants differ.

Semantic models use the original source of one project plus a common pool of referenced DLLs, without the current project's binary. This resolves most references, including external types, but is deliberately not a build of the decompilation. A resolved site may bind to an interface declaration, a base declaration, or a binary-only target. Reflection, Unity message strings, data-driven dispatch, delegate targets at runtime, virtual selection, native/Burst code, iterator execution after creation, and Harmony rewrites require source/IL tracing or runtime evidence. Signal hits also include comments and strings. No compilation error count or cross-project completeness claim is implied by the bound-edge count.

The scanner includes hidden and ignored paths, plus generated C# under obj/bin, and excludes only .git internals. Generated files are syntax-indexed without adding them to the project semantic model. The current preprocessor branch is parsed without build-specific defines. See [COVERAGE.md](../COVERAGE.md) for exact unresolved counts and syntax issue locations.
