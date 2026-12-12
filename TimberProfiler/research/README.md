# Timber Profiler research

Start with the [implementation roadmap](IMPLEMENTATION_ROADMAP.md). Use the [decisions](DECISIONS.md) to check scope and alternatives, the [validation plan](RUNTIME_VALIDATION.md) to prepare a game run, and the [backlog](RESEARCH_BACKLOG.md) to resume a specific research question.

## Evidence

- **Static** means confirmed in profiler or game source, or in selected installed managed IL. This establishes the code path, not live hook reachability.
- **Observed** means verified in existing game logs or captures. Two TXT/CSV pairs agreed on frame and tick counts. The deep capture also recorded hook removal during a hitch. Neither was a controlled overhead or causality experiment.
- **Hypothesis** means a plausible design or explanation to test. **Open** means the evidence cannot settle the question yet. The experiments list what would settle it.

The available findings from the original audit are preserved as a [reconstructed audit record](PROFILER_AUDIT.md), with source anchors in the roadmap. The original response was not available verbatim. Game-side evidence is preserved here:

| Document | Use |
|---|---|
| [Profiler audit](PROFILER_AUDIT.md) | Reconstructed baseline findings and evidence limits |
| [Assembly map](ASSEMBLY_MAP.md) and [coverage](COVERAGE.md) | Scope, checked code, installed IL provenance and limitations |
| [Source index](SOURCE_INDEX/README.md) | Query the existing SQLite snapshot by symbol, caller, dependency, or signal |
| [Existing diagnostics](EXISTING_DIAGNOSTICS.md) | Readable counters, reset/publish timing and side effects |
| [Execution boundaries](EXECUTION_BOUNDARIES.md) and [hook candidates](HOOK_CANDIDATES.md) | Candidate IDs, exact signatures, evidence and competing approaches |

For follow-up work, start from the smallest relevant entry and consult its linked evidence. Query the existing index before opening a new source area. Rebuild it only when the corpus changes or a specific query requires a missing field.
