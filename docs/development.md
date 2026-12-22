# Development

Run commands from the main checkout in PowerShell 7. Setup creates ignored folders and configures the repository identity and hooks. Keep the existing multi-root workspace local. Open the repository root for a single Source Control view if parent repository discovery is disabled.

## Build and test

Use the folder name or `-All`. The wrappers target the mod project and its unit test project. They pass `Deploy=false`. Use `-Configuration Release` for release builds and `-NoRestore` after restoring dependencies. For nonstandard game installations set the GameDir and WorkshopDir environment variables before launching PowerShell or use each project's local MSBuild overrides. Local files in one checkout are not copied to another.

```powershell
./tools/build.ps1 -All
./tools/test.ps1 -All
./tools/verify.ps1
```

## Local experiments

Use each project's ignored `.local/` folders for experiments, build output, tests, logs, benchmarks and scratch files. Unit tests outside the test project are not discovered automatically. For changes to normal source or test files use an isolated checkout.

```powershell
./tools/experiment.ps1 create Beaver_Breeze wind-test
./.worktrees/wind-test/tools/build.ps1 Beaver_Breeze
./tools/experiment.ps1 list
./tools/experiment.ps1 remove wind-test
```

An experiment starts at the current commit with detached HEAD. Add `-Branch` at creation to keep commits on a named branch. Copy selected edits back or cherry-pick commits. Removal refuses unsaved edits, ignored files including build output, and commits without a branch or tag. Save your work and clear generated files before removal. Named branches survive removal.

## Git workflow

Use main for integration and short-lived branches such as `fix/building-rules/validation`. Historical side branches are under `legacy/` and represent individual projects. Inspect old snapshots in separate worktrees. Scope commits by project, for example `fix(building-rules): validate placement`. Tag each release independently, for example `beaver-breeze/v1.3.0`.

## Local checks

Setup configures the repository identity and installs hooks through core.hooksPath. Add confidential exclusions to Git's local info/exclude and literal blocked terms to info/blocked-terms, one per line. Keep these rules outside tracked files. Hooks check staged objects and messages and report counts only. Verification checks the index, identity, commit trailers, layout and connectivity. These checks cannot detect every secret or control filesystem access. Review public assets separately before sharing.
