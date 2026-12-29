#!/usr/bin/env bash
set -euo pipefail

# Copies the lightweight shader-builder Unity project to fast NTFS scratch, runs Unity 2022.3.26f1
# batchmode to compile flat-shaders.bundle (Linear + Single-Pass Instanced stereo), and copies
# the resulting AssetBundle into prebuilt/flat-shaders.bundle.

TOOLS_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
COMPONENT_DIR="$(cd -- "$TOOLS_DIR/.." && pwd)"
VR_REPO="$(cd -- "$COMPONENT_DIR/../.." && pwd)"
GEN_SRC_DIR="$TOOLS_DIR/shader-builder/Assets/FlatCompatShaders/Generated"
MANIFEST_SRC="$GEN_SRC_DIR/shader-manifest.json"
OUT_BUNDLE_DIR="$COMPONENT_DIR/prebuilt"
UNITY_TIMEOUT="${SFM_UNITY_TIMEOUT:-600}"

read_unity_exe_from_local_yaml() {
    local yaml="$VR_REPO/game.local.yaml"
    [[ -f "$yaml" ]] || return 0
    awk -F': ' '/^[[:space:]]*unityExe:/ { sub(/^[[:space:]]*unityExe:[[:space:]]*/, ""); gsub(/^["'\'']|["'\'']$/, ""); print; exit }' "$yaml"
}

UNITY_EXE="${SFM_UNITY_EXE:-$(read_unity_exe_from_local_yaml)}"
if [[ -z "$UNITY_EXE" || ! -f "$UNITY_EXE" ]]; then
    echo "Unity executable not found (set SFM_UNITY_EXE or unityProject.unityExe in game.local.yaml): '$UNITY_EXE'" >&2
    exit 1
fi

if [[ ! -f "$MANIFEST_SRC" ]]; then
    echo "Missing $MANIFEST_SRC — run tools/sync-flat-compat.ts first." >&2
    exit 1
fi

SCRATCH_DIR="${SFM_SHADER_BUILDER_SCRATCH:-/mnt/d/SFM/SFM-HFF-VR/scratch/flat-shader-builder}"

mkdir -p "$SCRATCH_DIR/Assets/Editor" "$SCRATCH_DIR/Assets/FlatCompatShaders" "$SCRATCH_DIR/Packages" "$SCRATCH_DIR/ProjectSettings" "$OUT_BUNDLE_DIR"

rm -rf "$SCRATCH_DIR/Assets/FlatCompatShaders/Generated" \
       "$SCRATCH_DIR/Assets/FlatCompatShaders/Materials" \
       "$SCRATCH_DIR/BuildOutput" \
       "$SCRATCH_DIR/unity-build.log"
cp -r "$GEN_SRC_DIR" "$SCRATCH_DIR/Assets/FlatCompatShaders/Generated"
cp "$TOOLS_DIR/shader-builder/Assets/Editor/BuildFlatShaders.cs" "$SCRATCH_DIR/Assets/Editor/BuildFlatShaders.cs"
cp "$TOOLS_DIR/shader-builder/Packages/manifest.json" "$SCRATCH_DIR/Packages/manifest.json"
cp "$TOOLS_DIR/shader-builder/ProjectSettings/ProjectVersion.txt" "$SCRATCH_DIR/ProjectSettings/ProjectVersion.txt"

WIN_PROJECT="$(wslpath -w "$SCRATCH_DIR")"
WIN_OUT="$(wslpath -w "$SCRATCH_DIR/BuildOutput")"
WIN_LOG="$(wslpath -w "$SCRATCH_DIR/unity-build.log")"

echo "[build-shaders] Building flat-shaders.bundle via Unity 2022.3.26f1 batchmode (timeout=${UNITY_TIMEOUT}s)..."
set +e
"$VR_REPO/tools/win-exe.sh" -t "$UNITY_TIMEOUT" "$UNITY_EXE" \
    -batchmode -nographics -quit \
    -projectPath "$WIN_PROJECT" \
    -buildTarget Win64 \
    -executeMethod Sfm.FlatBridge.ShaderBuilder.BuildFlatShaders.Build \
    -sfmOutputDir "$WIN_OUT" \
    -logFile "$WIN_LOG"
UNITY_EXIT=$?
set -e

if [[ $UNITY_EXIT -ne 0 ]]; then
    echo "[build-shaders] Unity exited with code $UNITY_EXIT. Relevant log lines:" >&2
    if [[ -f "$SCRATCH_DIR/unity-build.log" ]]; then
        tr -d '\r' < "$SCRATCH_DIR/unity-build.log" | grep -E "BuildFlatShaders|Shader error|error CS|Exception|Aborting batchmode" | tail -n 60 >&2 || true
    fi
    exit $UNITY_EXIT
fi

BUNDLE_NAME="$(awk -F'"' '/"bundleName"/ { print $4; exit }' "$MANIFEST_SRC")"
BUNDLE_NAME="${BUNDLE_NAME:-flat-shaders.bundle}"
cp "$SCRATCH_DIR/BuildOutput/$BUNDLE_NAME" "$OUT_BUNDLE_DIR/$BUNDLE_NAME"
tr -d '\r' < "$SCRATCH_DIR/unity-build.log" | grep "BuildFlatShaders" || true
ls -lh "$OUT_BUNDLE_DIR/$BUNDLE_NAME"
