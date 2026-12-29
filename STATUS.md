# Pipeline Status

Stage tracking for the active game baseline declared in [`game.yaml`](game.yaml).
Stage lock rules live in [`docs/workflow.md`](docs/workflow.md); execution gates live in [`docs/runbooks/README.md`](docs/runbooks/README.md).

## Stage 0 — Baseline (Hard-Lock #1)

- [x] `original/files/` verified with `original/manifest.json` (`./original/check.sh`)
- [x] `game.yaml` configured (`game.name`, `game.version`, `game.exeName`, `game.dataDir`, `game.unityVersion`, `game.scriptingBackend`)
- [x] Local providers and secrets configured in gitignored `game.local.yaml`

## Stage 1 — Static Extraction (Soft-Lock)

### Stage 1a — Binary & code extraction
- [x] `extracted/il2cpp-metadata` (N/A — `mono` backend)
- [x] `extracted/cpp2il` (N/A — `mono` backend)
- [x] `extracted/decompiled-cs`

### Stage 1b — Independent extracts
- [x] `extracted/unity-assets`
- [x] `extracted/bepinex-libs`

## Stage 2 — Source Loop (Replayable until Unity Handoff)

- [x] `extracted/reconstructed-cs`
- [x] `extracted/polished-cs`

## Hard-Lock #2 — Unity Handoff

- [x] **2a — Freeze & init**: Static C# pipeline frozen at baseline Git tag; NTFS Unity repo initialized
- [x] **2b — Bootstrap**: Standalone Unity Editor repo bootstrapped (`0` compile errors, UPM/compute/shader rebind complete)
- [x] **2c — Custom shaders**: Remaining `DummyShader` stubs reconstructed & verified (`0` DummyShaders, `verify-shaders` clean; overrides tracked in `extracted/reconstructed-shaders/overrides/` for future baselines)
- [x] **2d — Anchor `sfm/upstream`**: Converged handoff baseline committed, `sfm/upstream` + `sfm/upstream-v<version>` tagged, and `unity-project/sources` pinned

> [!IMPORTANT]
> Once Unity Handoff is completed, Stages 0–2 are hard-locked for the Unity project. Do not regenerate `extracted/` expecting changes to flow into `unity-project/sources`; ongoing Unity fixes belong directly in the standalone Unity repository.

## Stage 3 — Ongoing Work

- [x] **Unity project** (`unity-project/sources`) — Stage 3a complete (Phase A static/Editor audit + Phase B live visual/log parity verified; `MAE=0.0008/255` on Startup, `0` errors across `MainMenu`/`Intro`/`Ice_merged`/`River`)
- [ ] **Runtime mods & profiles** (`mods/`, `profiles/`) — active development (`profiles/rebuilt` + `Sfm.Mods.RuntimeControl` + `Sfm.Mods.DesktopBypass` operational)
