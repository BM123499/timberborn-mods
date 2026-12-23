# Development

Run commands from the main checkout in PowerShell 7. Setup creates ignored folders and installs repository-local hooks without changing your Git identity or signing settings. Keep the existing multi-root workspace local. Open the repository root for a single Source Control view if parent repository discovery is disabled.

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

### Commit messages

Use `type(scope): description` or `type: description` for shared work. Use lowercase names and a space after the colon. A breaking change may use `!` before the colon.

- Types include `feat`, `fix`, `perf`, `refactor`, `test`, `docs`, `build`, `chore` and `release`.
- Scopes include `beaver-breeze`, `beaver-currents`, `building-rules`, `timber-profiler`, `timber-reload`, `tools`, `docs` and `repo`.
- Standard Git merge, revert and autosquash subjects are accepted. Identity and privacy checks still apply.

### Release a mod

Commit the new numeric `major.minor.patch` version in the mod's `mod/manifest.json` along with the release changes. With a clean working tree and up-to-date local tags, run the release command.

```powershell
./tools/release.ps1 Beaver_Breeze
```

For a committed version of 1.3.0 this creates the local annotated tag `beaver-breeze/v1.3.0` at HEAD. Existing tags and lower versions are refused. The command leaves files and commits untouched. Push the branch normally, then use the exact tag push command printed by the script when ready. The script does not publish a GitHub release.

### Push checks

Before pushing, Git checks outgoing branch and tag names, tag annotations, commit identities, messages and changed files. Intermediate commits are checked even if later commits undo the changes. New refs can require a full history scan. If blocked, review the outgoing history locally before retrying. Builds and unit tests remain manual.

## Local checks

Use your GitHub login as the Git author name and the matching no-reply address shown in [GitHub email settings](https://github.com/settings/emails). Set both in this clone before committing or running verification. Replace both placeholders with your own values.

```powershell
git config --local user.name "YOUR-LOGIN"
git config --local user.email "YOUR-GITHUB-NOREPLY-ADDRESS"
```

Setup installs hooks through core.hooksPath. Add confidential exclusions to Git's local info/exclude and literal blocked terms to info/blocked-terms, one per line. Keep these rules outside tracked files. Hooks check staged objects and messages and report counts only. Verification checks the index, identity, commit trailers, layout and connectivity. These checks cannot detect every secret or control filesystem access. Review public assets separately before sharing.
