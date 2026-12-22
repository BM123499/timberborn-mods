"""Build the SQLite corpus index from SourceIndexer NDJSON. Python 3.10+, standard library."""
import argparse
import json
import sqlite3
from collections import defaultdict
from pathlib import Path

SCHEMA = """
PRAGMA user_version = 1;
CREATE TABLE assemblies(id TEXT PRIMARY KEY, name TEXT, project_file TEXT, origin TEXT, metadata INTEGER);
CREATE TABLE files(path TEXT PRIMARY KEY, assembly TEXT, sha256 TEXT, lines INTEGER,
                   role TEXT, semantic INTEGER, state TEXT);
CREATE TABLE dependencies(assembly TEXT, kind TEXT, target TEXT, hint TEXT);
CREATE TABLE metadata_assemblies(name TEXT PRIMARY KEY, file TEXT, input INTEGER, version TEXT,
                                 mvid TEXT, types INTEGER, methods INTEGER);
CREATE TABLE metadata_dependencies(assembly TEXT, target TEXT, version TEXT);
CREATE TABLE namespaces(assembly TEXT, file TEXT, name TEXT, line INTEGER);
CREATE TABLE symbols(assembly TEXT, file TEXT, id TEXT, canonical TEXT, parent TEXT, line INTEGER,
                     end_line INTEGER, kind TEXT, syntax TEXT, name TEXT, signature TEXT,
                     namespace TEXT, declared_type TEXT, flags TEXT);
CREATE TABLE relations(assembly TEXT, file TEXT, line INTEGER, origin TEXT, kind TEXT, target TEXT, text TEXT);
CREATE TABLE edges(assembly TEXT, file TEXT, line INTEGER, column INTEGER, origin TEXT, kind TEXT,
                   name TEXT, spelling TEXT, target TEXT, target_assembly TEXT, display TEXT,
                   status TEXT, candidates TEXT);
CREATE TABLE signals(assembly TEXT, file TEXT, line INTEGER, family TEXT, term TEXT);
CREATE TABLE issues(scope TEXT, key TEXT, code TEXT, message TEXT, line INTEGER);
"""
INDEXES = """
CREATE INDEX files_assembly ON files(assembly);
CREATE INDEX dependencies_source ON dependencies(assembly);
CREATE INDEX dependencies_target ON dependencies(target);
CREATE INDEX metadata_dependencies_source ON metadata_dependencies(assembly);
CREATE INDEX namespace_name ON namespaces(name);
CREATE INDEX symbol_id ON symbols(id);
CREATE INDEX symbol_name ON symbols(name, kind);
CREATE INDEX symbol_assembly ON symbols(assembly, kind);
CREATE INDEX symbol_file ON symbols(file, line);
CREATE INDEX relation_kind ON relations(kind, target);
CREATE INDEX relation_origin ON relations(origin);
CREATE INDEX edge_origin ON edges(origin);
CREATE INDEX edge_target ON edges(target);
CREATE INDEX edge_name ON edges(name, kind);
CREATE INDEX edge_assembly ON edges(assembly, status);
CREATE INDEX edge_file ON edges(file, line);
CREATE INDEX signal_family ON signals(family, term, assembly);
CREATE INDEX signal_assembly ON signals(assembly, family);
CREATE INDEX issues_scope ON issues(scope, code);
CREATE VIEW unresolved_edges AS SELECT * FROM edges WHERE status NOT IN ('bound', 'syntax_only');
CREATE VIEW lifecycle_implementations AS
  SELECT DISTINCT r.assembly, r.file, r.line, s.signature AS runtime_type,
         r.target AS interface_member, r.text AS implementation
  FROM relations r JOIN symbols s ON s.id = r.origin AND s.file = r.file
  WHERE r.kind = 'implements_member' AND (
    r.target LIKE '%|M:Timberborn.SingletonSystem.I%'
    OR r.target LIKE '%|M:Timberborn.TickSystem.I%Tickable%'
    OR r.target LIKE '%|M:Timberborn.BaseComponentSystem.I%'
    OR r.target LIKE '%|M:Timberborn.ModManagerScene.IModStarter.%'
    OR r.target LIKE '%|M:Timberborn.Multithreading.IParallelizer%Task.%');
CREATE VIEW execution_evidence AS
  SELECT assembly, file, line, family, term FROM signals
  WHERE family IN ('unity_profiling', 'alloc_gc', 'timing', 'diagnostics',
    'thread_sync', 'task_job', 'registration_dispatch', 'di');
"""
BATCH = 8000


def load_index(ndjson: Path, destination: Path):
    if destination.exists():
        raise SystemExit(f"Choose a new destination: {destination} already exists.")
    with sqlite3.connect(destination) as db:
        db.executescript(SCHEMA)
        columns = {
            name: tuple(row[1] for row in db.execute(f"PRAGMA table_info({name})"))
            for (name,) in db.execute("SELECT name FROM sqlite_schema WHERE type='table'")
        }
        inserts = {
            name: f"INSERT INTO {name} VALUES ({','.join('?' for _ in fields)})"
            for name, fields in columns.items()
        }
        pending = defaultdict(list)
        with ndjson.open(encoding="utf-8") as stream:
            for line in stream:
                record = json.loads(line)
                table, values = record["table"], record["row"]
                pending[table].append(tuple(values.get(field) for field in columns[table]))
                if len(pending[table]) >= BATCH:
                    db.executemany(inserts[table], pending[table])
                    pending[table].clear()
        for table, rows in pending.items():
            db.executemany(inserts[table], rows)
        db.executescript(INDEXES)
        db.execute("ANALYZE")
        db.commit()
        result = db.execute("PRAGMA quick_check").fetchone()[0]
        if result != "ok":
            raise RuntimeError(result)
        for name in columns:
            print(f"{name}: {db.execute(f'SELECT count(*) FROM {name}').fetchone()[0]}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ndjson", type=Path)
    parser.add_argument("out", type=Path)
    args = parser.parse_args()
    load_index(args.ndjson, args.out)
