# Development

This repository develops the **Human Fall Flat VR** & **Flat** mods and hosts the underlying Source-First Modding (`SFM`) recovery workspace configured for the baseline declared in [`game.yaml`](game.yaml) (live pipeline progress is tracked in [`STATUS.md`](STATUS.md)).

## Building & Packaging Mods

Fresh clones and CI compile all mods solely from the tracked stripped reference packages in [`mods/mixa3607--SfmMods/refs/`](mods/mixa3607--SfmMods/README.md) and prebuilt compatibility binaries in [`mods/mixa3607--FlatBridge/prebuilt/`](mods/mixa3607--FlatBridge/README.md)—neither `original/files/`, a sibling flat repository, nor Unity Editor is required for normal mod builds.

### Build & Test Individual Solutions

```sh
# SfmMods (Shared, ConfigReloader, LanTransport, DesktopBypass, RuntimeControl)
dotnet build mods/mixa3607--SfmMods/src/Sfm.Mods.slnx -c Release
(cd mods/mixa3607--SfmMods && dotnet test src/Sfm.Mods.slnx -c Release --no-build)
dotnet publish mods/mixa3607--SfmMods/src/Sfm.Mods.slnx -c Release --no-build

# FlatBridge (Preloader, VR plugin, Flat host plugin, FlatLevelRepacker CLI)
dotnet publish mods/mixa3607--FlatBridge/src/FlatBridge.slnx -c Release
```

### Package All Release Archives

```sh
./mods/package-release.sh
```

`mods/package-release.sh` resolves SemVer from an exact `v*` tag on `HEAD` (falling back to `0.0.0-g<short_sha>`), builds BepInEx payloads via Docker Buildx when missing (pass `--rebuild-bepinex` to force a rebuild), compiles/tests/publishes both solutions plus a self-contained `win-x64` `FlatLevelRepacker.exe`, and writes the VR/Flat modular archives, `VR-User-All-In-One-*.zip`, `Flat-User-All-In-One-*.zip`, and `SHA256SUMS.txt` into disposable `mods/output/release/`.

Pushing a `v*` Git tag runs [`.github/workflows/release.yml`](.github/workflows/release.yml), which uploads all packaged archives + `SHA256SUMS.txt` as workflow artifacts and creates or updates a draft GitHub Release with the two `*-User-All-In-One-*.zip` bundles.

### Updating After a Game Patch

- **VR baseline update**: refresh `Sfm.GameRefs.HumanFallFlatVR` and `Game.props` via `./tools/sfm-tools.sh mods sync` (see [`mods/mixa3607--SfmMods/README.md`](mods/mixa3607--SfmMods/README.md)).
- **Flat baseline update**: regenerate `Sfm.GameRefs.HumanFallFlat`, re-sync missing Flat scripts/shaders, and rebuild `FlatBridge` (see [`mods/mixa3607--FlatBridge/README.md`](mods/mixa3607--FlatBridge/README.md)).

## Verification & Contributor Rules

- Run `./tools/doctor.sh` to check WSL2/Windows prerequisites, Unity Editor, and pinned vendor tools.
- Run `./tools/check.sh` before committing to run `.NET` builds/tests, ReSharper InspectCode, Deno checks (`check`, `lint`, `fmt:check`, `test`, `docs-check`, `audit`), file-size/duplication hygiene checks, and shell/Python syntax checks.
- Follow [`AGENTS.md`](AGENTS.md) for repository boundaries, git workflow, and documentation rules, and follow [`.NET conventions`](docs/dotnet-conventions.md) and [`Deno conventions`](docs/deno-conventions.md) for toolkit and mod code.

## Recovery Pipeline & Workspace Docs

```mermaid
flowchart LR
    original["original/files"] --> extract["1. Extract & Decompile"]
    extract --> source["2. Reconstruct & Polish"]
    source --> unity["3a. Standalone Unity Project"]
    source --> mods["3b. Mods & Profiles"]
    original --> mods
```

- [Setup & onboarding](docs/setup.md) — host requirements (Windows + WSL2), game onboarding, `game.yaml` / `game.local.yaml`, and vendor tools.
- [Pipeline workflow & stage locks](docs/workflow.md) — stage boundaries, change propagation rules, and exit criteria.
- [Operator runbooks](docs/runbooks/README.md) — stage-by-stage execution playbooks, approval gates, and WSL ↔ Windows interop rules.
- [Tested stack & field notes](docs/tested-stack.md) — verified stack details and known boundaries.
- [Repository status](STATUS.md) — current stage checklist for the active baseline.
- [All docs & conventions](docs/README.md) — documentation index.

## Component Entry Points

- [`mods/`](mods/README.md) — mod recipes, BepInEx loader builds, `FlatBridge`, `SfmMods`, and release packaging.
- [`profiles/`](profiles/README.md) — layered Windows game profiles for local testing and runtime control.
- [`extracted/`](extracted/README.md) — extraction and source-materialization recipes.
- [`tools/dotnet/`](tools/dotnet/README.md) — `.NET` CLIs and libraries (`Sfm.Tools`, `Sfm.Il2Cpp`, `Sfm.AssetRipper`, shader verifier).
- [`tools/deno/`](tools/deno/README.md) — `Deno` tools (MCP servers, LLM batch runners, docs & hygiene checks).
- [`unity-project/`](unity-project/README.md) — standalone Unity project submodule pointer (`sources/`).
- [`AGENTS.md`](AGENTS.md) — repository structure, write boundaries, and contributor rules.
