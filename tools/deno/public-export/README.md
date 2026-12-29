# Public Export CLI

Mirrors Git-tracked files (`git ls-files -s -z`) from this repository into a separate public Git repository while
excluding configured globs. Preserves file modes (`100644`/`100755`), symlinks (`120000`), and submodule gitlinks
(`160000`) without overwriting `.git/` during tree sync or creating commits automatically (submodule gitlinks are
updated in the target index via `git update-index`).

## Configuration

Uses the standard `--tool public-export` 5-layer configuration ([`config.md`](../../dotnet/Sfm.Tools/docs/config.md),
[`deno-conventions.md`](../../../docs/deno-conventions.md)) under the `publicExport` section:

- Defaults live in [`appsettings.yaml`](appsettings.yaml).
- Repository exclusions live in `config/public-export.yaml`.
- Machine-local target repository settings belong in gitignored `config/public-export.local.yaml`:
  - `publicExport.targetDir`: root directory of an initialized Git repository outside the source repository.
  - `publicExport.targetRepo`: optional expected `origin` remote URL verified via `git remote get-url origin`.

## Invariants

- Refuses to run on a dirty source worktree unless `publicExport.allowDirty` is `true`.
- Refuses targets that are not the root of a separate Git repository, overlap the source repository, or fail the
  `publicExport.targetRepo` origin check.
- Refuses to traverse symlinked ancestors inside the target repository and writes files atomically (never mutating
  through hard links).
- Rejects Git LFS pointer files (`forbidLfsPointers: true`), oversized files (`maxFileSizeMb`), and broken `.gitmodules`
  references before writing.
- Deletes stale files and removed submodule gitlinks in the target when `deleteExtra: true`, leaving `.git/` and active
  submodule mount directories intact.

## Run

```sh
cd tools/deno
deno task public-export plan
deno task public-export sync
```

Outputs a JSON summary to `stdout` and diagnostics to `stderr`. Verify changes with `./tools/check.sh deno`.
