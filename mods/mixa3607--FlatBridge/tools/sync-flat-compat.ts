#!/usr/bin/env -S deno run --allow-read --allow-write --allow-env
/**
 * Syncs Flat -> VR compatibility assets (missing shaders + missing scripts + moved types)
 * by diffing SFM-HFF-Flat and SFM-HFF-VR extracted SFM datasets.
 *
 * Manual files in shader-overrides/ and script-overrides/ are never overwritten and always
 * take precedence over auto-generated copies.
 */
import { DatabaseSync } from "node:sqlite";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const TOOLS_DIR = dirname(fileURLToPath(import.meta.url));
const COMPONENT_DIR = resolve(TOOLS_DIR, "..");
const VR_REPO = resolve(COMPONENT_DIR, "..", "..");
const FLAT_REPO = Deno.env.get("SFM_FLAT_REPO") ?? resolve(VR_REPO, "..", "SFM-HFF-Flat");

const VR_DB_PATH = join(VR_REPO, "extracted/unity-assets/output/unity-assets.sqlite");
const FLAT_DB_PATH = join(FLAT_REPO, "extracted/unity-assets/output/unity-assets.sqlite");
const FLAT_SHADERS_DIR = join(FLAT_REPO, "extracted/reconstructed-shaders/overrides");
const FLAT_CS_DIR = join(FLAT_REPO, "extracted/decompiled-cs/output/cs-code");
const VR_CS_DIR = join(VR_REPO, "extracted/decompiled-cs/output/cs-code");

const SHADER_OVERRIDES_DIR = join(TOOLS_DIR, "shader-overrides");
const SHADER_GEN_DIR = join(TOOLS_DIR, "shader-builder/Assets/FlatCompatShaders/Generated");
const SCRIPT_OVERRIDES_DIR = join(TOOLS_DIR, "script-overrides");
const SCRIPT_GEN_DIR = join(TOOLS_DIR, "CompatScripts/generated");
const SCRIPT_MANIFEST_PATH = join(COMPONENT_DIR, "prebuilt/flat-scripts-manifest.tsv");

const IGNORED_SHADER_PREFIXES = ["Hidden/"];

// Top-level directories in Flat Assembly-CSharp that moved to VR Unity packages or are platform/UI-only.
const EXCLUDED_CS_TOP_DIRS = new Set([
  "TMPro",
  "UnityEngine", // PostProcessing moved to Unity.Postprocessing.Runtime.dll
  "I2",
  "InControl",
  "Multiplayer", // NetTransportUNet
]);

// Root-level Flat-only files that are UI/platform/hardware integrations not used by playable scenes.
const EXCLUDED_CS_FILES = new Set([
  "Assembly-CSharp/GetWorkshopHighlights.cs",
  "Assembly-CSharp/MultiplayerLobbyParams.cs",
  "Assembly-CSharp/ParentalMenu.cs",
  "Assembly-CSharp/SteamRichPresence.cs",
  "Assembly-CSharp/SteelSeriesHFF.cs",
  "Assembly-CSharp/WorkshopShowreel.cs",
]);

// Declarative source transforms for large Flat files that only differ by a renamed helper type or property.
// Every rule asserts that the pattern matched so upstream Flat edits never fail silently.
const SCRIPT_SOURCE_TRANSFORMS: Record<string, Array<{ pattern: RegExp; replacement: string; label: string }>> = {
  "Assembly-CSharp/MeshShatter.cs": [
    { pattern: /\bShard\b/g, replacement: "FlatCompatShard", label: "Shard -> FlatCompatShard" },
    {
      pattern: /component\.IsKinematic\s*=\s*!afterShatter;/g,
      replacement: "// VR NetBody omits IsKinematic; parent Rigidbody handles it.",
      label: "NetBody.IsKinematic removal",
    },
  ],
};

interface ShaderEntry {
  name: string;
  source: "override" | "reconstructed" | "builtin";
  fileName?: string;
}

interface MovedTypeEntry {
  fromAssembly: string;
  toAssembly: string;
  namespace: string;
  className: string;
}

interface NonDefaultRouteEntry {
  fullName: string;
  targetAssembly: string;
}

function readGameVersion(repoRoot: string): string {
  const path = join(repoRoot, "game.yaml");
  try {
    const yaml = Deno.readTextFileSync(path);
    const m = yaml.match(/^\s*version:\s*["']?([^"'\n#]+)["']?/m);
    return m ? m[1].trim() : "unknown";
  } catch (err) {
    if (err instanceof Deno.errors.NotFound) return "unknown";
    throw err;
  }
}

function ensureCleanDir(dir: string): void {
  try {
    Deno.removeSync(dir, { recursive: true });
  } catch (err) {
    if (!(err instanceof Deno.errors.NotFound)) throw err;
  }
  Deno.mkdirSync(dir, { recursive: true });
}

function indexShaderFilesByName(dir: string): Map<string, string> {
  const map = new Map<string, string>();
  let names: string[];
  try {
    names = [...Deno.readDirSync(dir)]
      .filter((e) => e.isFile && e.name.endsWith(".shader"))
      .map((e) => e.name)
      .sort();
  } catch (err) {
    if (err instanceof Deno.errors.NotFound) return map;
    throw err;
  }

  for (const name of names) {
    const text = Deno.readTextFileSync(join(dir, name));
    const m = text.match(/^\s*Shader\s+"([^"]+)"/m);
    if (m) map.set(m[1], name);
  }
  return map;
}

function walkCsFiles(root: string): string[] {
  const results: string[] = [];
  function visit(dir: string): void {
    let entries: Deno.DirEntry[];
    try {
      entries = [...Deno.readDirSync(dir)];
    } catch (err) {
      if (err instanceof Deno.errors.NotFound) return;
      throw err;
    }
    for (const entry of entries) {
      const full = join(dir, entry.name);
      if (entry.isDirectory) {
        visit(full);
      } else if (entry.isFile && entry.name.endsWith(".cs")) {
        results.push(relative(root, full).replaceAll("\\", "/"));
      }
    }
  }
  visit(root);
  return results.sort();
}

function applySourceTransforms(asmRel: string, src: string): string {
  const rules = SCRIPT_SOURCE_TRANSFORMS[asmRel];
  if (!rules) return src;
  let result = src;
  for (const rule of rules) {
    if (!rule.pattern.test(result)) {
      throw new Error(
        `Source transform '${rule.label}' did not match ${asmRel}; upstream Flat source changed — update SCRIPT_SOURCE_TRANSFORMS or move to script-overrides/.`,
      );
    }
    rule.pattern.lastIndex = 0;
    result = result.replace(rule.pattern, rule.replacement);
  }
  return result;
}

function syncShaders(flatDb: DatabaseSync, vrDb: DatabaseSync, flatVer: string, vrVer: string): ShaderEntry[] {
  const vrShaders = new Set(
    (vrDb.prepare("SELECT name FROM shaders").all() as { name: string }[]).map((r) => r.name),
  );
  const flatShaders = (flatDb.prepare("SELECT name FROM shaders ORDER BY name").all() as { name: string }[])
    .map((r) => r.name);

  const reconstructedMap = indexShaderFilesByName(FLAT_SHADERS_DIR);
  const overrideMap = indexShaderFilesByName(SHADER_OVERRIDES_DIR);

  ensureCleanDir(SHADER_GEN_DIR);

  const entries: ShaderEntry[] = [];
  for (const name of flatShaders) {
    if (vrShaders.has(name)) continue;
    if (IGNORED_SHADER_PREFIXES.some((p) => name.startsWith(p))) continue;

    const overrideFile = overrideMap.get(name);
    if (overrideFile) {
      Deno.copyFileSync(join(SHADER_OVERRIDES_DIR, overrideFile), join(SHADER_GEN_DIR, overrideFile));
      entries.push({ name, source: "override", fileName: overrideFile });
      continue;
    }

    const reconFile = reconstructedMap.get(name);
    if (reconFile) {
      Deno.copyFileSync(join(FLAT_SHADERS_DIR, reconFile), join(SHADER_GEN_DIR, reconFile));
      entries.push({ name, source: "reconstructed", fileName: reconFile });
      continue;
    }

    entries.push({ name, source: "builtin" });
  }

  // Also include any explicit override shaders that replace a broken native VR shader.
  const included = new Set(entries.map((e) => e.name));
  for (const [name, fileName] of overrideMap.entries()) {
    if (included.has(name)) continue;
    Deno.copyFileSync(join(SHADER_OVERRIDES_DIR, fileName), join(SHADER_GEN_DIR, fileName));
    entries.push({ name, source: "override", fileName });
  }

  entries.sort((a, b) => a.name.localeCompare(b.name));
  const manifest = {
    flatVersion: flatVer,
    vrVersion: vrVer,
    bundleName: "flat-shaders.bundle",
    shaders: entries,
  };
  Deno.writeTextFileSync(
    join(SHADER_GEN_DIR, "shader-manifest.json"),
    JSON.stringify(manifest, null, 2) + "\n",
  );
  return entries;
}

function syncScripts(flatDb: DatabaseSync, vrDb: DatabaseSync, flatVer: string, vrVer: string): {
  moved: MovedTypeEntry[];
  routes: NonDefaultRouteEntry[];
  generatedCount: number;
  overrideCount: number;
} {
  const vrScriptsExact = new Set(
    (vrDb.prepare("SELECT assembly, namespace, class_name FROM scripts").all() as {
      assembly: string;
      namespace: string;
      class_name: string;
    }[]).map((r) => `${r.assembly}|${r.namespace}|${r.class_name}`),
  );

  const vrByNsCls = new Map<string, string>();
  for (
    const r of vrDb.prepare("SELECT assembly, namespace, class_name FROM scripts").all() as {
      assembly: string;
      namespace: string;
      class_name: string;
    }[]
  ) {
    vrByNsCls.set(`${r.namespace}|${r.class_name}`, r.assembly);
  }

  const flatUsedRows = flatDb.prepare(`
    SELECT DISTINCT s.assembly, s.namespace, s.class_name
    FROM components c
    JOIN scripts s ON c.script_guid = s.guid AND c.script_file_id = s.file_id
    ORDER BY s.assembly, s.namespace, s.class_name
  `).all() as { assembly: string; namespace: string; class_name: string }[];

  const moved: MovedTypeEntry[] = [];
  const routes: NonDefaultRouteEntry[] = [];
  for (const r of flatUsedRows) {
    const key = `${r.assembly}|${r.namespace}|${r.class_name}`;
    if (vrScriptsExact.has(key)) continue;

    const vrAsm = vrByNsCls.get(`${r.namespace}|${r.class_name}`);
    if (vrAsm) {
      moved.push({
        fromAssembly: `${r.assembly}.dll`,
        toAssembly: `${vrAsm}.dll`,
        namespace: r.namespace,
        className: r.class_name,
      });
    } else if (r.assembly !== "Assembly-CSharp") {
      const fullName = r.namespace ? `${r.namespace}.${r.class_name}` : r.class_name;
      routes.push({ fullName, targetAssembly: `${r.assembly}.dll` });
    }
  }

  // Sync missing C# files from Assembly-CSharp and HumanAPI; FlatCompatPreloader discovers exact
  // public top-level types directly from the compiled Sfm.FlatBridge.CompatScripts.dll via Cecil.
  ensureCleanDir(SCRIPT_GEN_DIR);
  const overrideFiles = new Set(walkCsFiles(SCRIPT_OVERRIDES_DIR));
  let generatedCount = 0;
  let overrideCount = 0;

  for (const asm of ["Assembly-CSharp", "HumanAPI"]) {
    const flatFiles = walkCsFiles(join(FLAT_CS_DIR, asm));
    const vrFiles = new Set(walkCsFiles(join(VR_CS_DIR, asm)));

    for (const rel of flatFiles) {
      if (vrFiles.has(rel)) continue;
      const topDir = rel.includes("/") ? rel.split("/")[0] : "";
      if (asm === "Assembly-CSharp" && EXCLUDED_CS_TOP_DIRS.has(topDir)) continue;

      const asmRel = `${asm}/${rel}`;
      if (EXCLUDED_CS_FILES.has(asmRel)) continue;

      if (overrideFiles.has(asmRel)) {
        overrideCount++;
        continue;
      }

      const rawText = Deno.readTextFileSync(join(FLAT_CS_DIR, asm, rel));
      const transformed = applySourceTransforms(asmRel, rawText);
      const destPath = join(SCRIPT_GEN_DIR, asmRel);
      Deno.mkdirSync(dirname(destPath), { recursive: true });
      Deno.writeTextFileSync(destPath, transformed);
      generatedCount++;
    }
  }

  // Write compact line-oriented TSV manifest (routes for non-Assembly-CSharp types + moved Unity package types).
  const lines = [
    `# flat-scripts-manifest v1 | flat=${flatVer} | vr=${vrVer}`,
    `# route<TAB>fullTypeName<TAB>targetAssembly`,
    `# moved<TAB>fromAssembly<TAB>toAssembly<TAB>namespace<TAB>className`,
    ...routes.map((r) => `route\t${r.fullName}\t${r.targetAssembly}`),
    ...moved.map((m) => `moved\t${m.fromAssembly}\t${m.toAssembly}\t${m.namespace}\t${m.className}`),
  ];

  Deno.mkdirSync(dirname(SCRIPT_MANIFEST_PATH), { recursive: true });
  Deno.writeTextFileSync(SCRIPT_MANIFEST_PATH, lines.join("\n") + "\n");

  return { moved, routes, generatedCount, overrideCount };
}

function main(): void {
  const flatVer = readGameVersion(FLAT_REPO);
  const vrVer = readGameVersion(VR_REPO);
  console.log(`Syncing Flat (${flatVer}) -> VR (${vrVer})`);
  console.log(`  FLAT_REPO = ${FLAT_REPO}`);
  console.log(`  VR_REPO   = ${VR_REPO}`);

  const flatDb = new DatabaseSync(FLAT_DB_PATH, { readOnly: true });
  let vrDb: DatabaseSync | null = null;
  try {
    vrDb = new DatabaseSync(VR_DB_PATH, { readOnly: true });
    const shaders = syncShaders(flatDb, vrDb, flatVer, vrVer);
    const { moved, routes, generatedCount, overrideCount } = syncScripts(flatDb, vrDb, flatVer, vrVer);

    const bySource = (s: string) => shaders.filter((x) => x.source === s).length;
    console.log(
      `Shaders synced: ${shaders.length} total ` +
        `(override=${bySource("override")}, reconstructed=${bySource("reconstructed")}, builtin=${bySource("builtin")})`,
    );
    console.log(
      `Scripts synced: ${generatedCount} generated + ${overrideCount} overridden files, ` +
        `${routes.length} non-default assembly route(s), ${moved.length} moved Unity package type(s)`,
    );
  } finally {
    vrDb?.close();
    flatDb.close();
  }
}

main();
