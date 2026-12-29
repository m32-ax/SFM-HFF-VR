import { dirname, join } from "@std/path";
import { removeIfExists } from "../lib/paths.ts";
import type { PublicExportConfig } from "./config.ts";
import {
  ensureSafeDir,
  isDirectoryNonEmpty,
  lstatIfExists,
  pruneEmptyDirectories,
  scanTargetTree,
  type TargetEntry,
  verifySafeAncestors,
  writeBytesAtomic,
} from "./fs_ops.ts";
import {
  type GitExecOptions,
  isWorktreeDirty,
  listGitlinks,
  listTrackedEntries,
  removeGitlinksFromIndex,
  stageGitlink,
  type TrackedEntry,
} from "./git.ts";
import {
  checkExcludedSubmodules,
  compileExcludeMatchers,
  inspectSourceEntries,
  isExcluded,
  validateTargetDirectory,
} from "./guardrails.ts";

export interface ExportCounts {
  includedFiles: number;
  includedSymlinks: number;
  includedSubmodules: number;
  excluded: number;
  add: number;
  update: number;
  unchanged: number;
  delete: number;
  submodulesAdd: number;
  submodulesUpdate: number;
  submodulesUnchanged: number;
  submodulesDelete: number;
}

export interface ExportReport {
  mode: "plan" | "sync";
  sourceRoot: string;
  targetDir: string;
  targetRepo: string | null;
  totalBytes: number;
  counts: ExportCounts;
}

interface ExportPlan {
  sourceRoot: string;
  targetDir: string;
  targetRepo: string | null;
  totalBytes: number;
  counts: ExportCounts;
  writes: TrackedEntry[];
  deletes: string[];
  submoduleWrites: SubmoduleWrite[];
  submoduleDeletes: string[];
  activeSubmodules: Set<string>;
}

interface SubmoduleWrite {
  entry: TrackedEntry;
  clearNonSubmoduleDir: boolean;
}

function bytesEqual(a: Uint8Array, b: Uint8Array): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (a[i] !== b[i]) return false;
  }
  return true;
}

async function diffSubmodule(
  entry: TrackedEntry,
  realTarget: string,
  targetGitlinks: ReadonlyMap<string, string>,
  deletesSet: ReadonlySet<string>,
  deleteExtra: boolean,
  counts: ExportCounts,
  submoduleWrites: SubmoduleWrite[],
): Promise<void> {
  counts.includedSubmodules++;
  const ancestorsClear = await verifySafeAncestors(realTarget, entry.path, deletesSet);
  const existingSha = targetGitlinks.get(entry.path);
  const targetPath = join(realTarget, entry.path);
  const existingInfo = ancestorsClear ? await lstatIfExists(targetPath) : null;

  let clearNonSubmoduleDir = false;
  if (existingInfo) {
    if (!existingInfo.isDirectory || existingInfo.isSymlink) {
      if (!deleteExtra) {
        throw new Error(
          `Cannot place submodule '${entry.path}': existing file/symlink blocks it (set deleteExtra: true to replace).`,
        );
      }
    } else if (existingSha === undefined) {
      const hasSubGit = await lstatIfExists(join(targetPath, ".git")) !== null;
      if (!hasSubGit && await isDirectoryNonEmpty(targetPath)) {
        if (!deleteExtra) {
          throw new Error(
            `Cannot place submodule '${entry.path}': existing non-empty directory blocks it (set deleteExtra: true to replace).`,
          );
        }
        clearNonSubmoduleDir = true;
      }
    }
  }

  const mountDirOk = existingInfo !== null && existingInfo.isDirectory && !existingInfo.isSymlink &&
    !clearNonSubmoduleDir;
  if (existingSha === undefined) {
    counts.submodulesAdd++;
    submoduleWrites.push({ entry, clearNonSubmoduleDir });
  } else if (existingSha !== entry.sha || !mountDirOk) {
    counts.submodulesUpdate++;
    submoduleWrites.push({ entry, clearNonSubmoduleDir });
  } else {
    counts.submodulesUnchanged++;
  }
}

async function diffFileOrSymlink(
  entry: TrackedEntry,
  realSource: string,
  realTarget: string,
  targetEntries: ReadonlyMap<string, TargetEntry>,
  fileSizes: ReadonlyMap<string, number>,
  deletesSet: ReadonlySet<string>,
  deleteExtra: boolean,
  counts: ExportCounts,
  writes: TrackedEntry[],
  signal?: AbortSignal,
): Promise<void> {
  const ancestorsClear = await verifySafeAncestors(realTarget, entry.path, deletesSet);
  const existing = targetEntries.get(entry.path);

  if (!existing && ancestorsClear) {
    const destInfo = await lstatIfExists(join(realTarget, entry.path));
    if (destInfo?.isDirectory && !destInfo.isSymlink && !deleteExtra) {
      throw new Error(
        `Cannot place '${entry.path}': existing directory blocks it (set deleteExtra: true to replace).`,
      );
    }
  }

  if (entry.mode === "120000") {
    counts.includedSymlinks++;
    if (!existing) {
      counts.add++;
      writes.push(entry);
    } else if (existing.kind !== "symlink") {
      counts.update++;
      writes.push(entry);
    } else {
      const [srcTarget, dstTarget] = await Promise.all([
        Deno.readLink(join(realSource, entry.path)),
        Deno.readLink(join(realTarget, entry.path)),
      ]);
      if (srcTarget !== dstTarget) {
        counts.update++;
        writes.push(entry);
      } else {
        counts.unchanged++;
      }
    }
    return;
  }

  counts.includedFiles++;
  const sourceSize = fileSizes.get(entry.path)!;
  const expectedExec = entry.mode === "100755";
  if (!existing) {
    counts.add++;
    writes.push(entry);
  } else if (
    existing.kind !== "file" ||
    existing.size !== sourceSize ||
    (Deno.build.os !== "windows" && existing.executable !== expectedExec)
  ) {
    counts.update++;
    writes.push(entry);
  } else {
    const [srcBytes, dstBytes] = await Promise.all([
      Deno.readFile(join(realSource, entry.path), { signal }),
      Deno.readFile(join(realTarget, entry.path), { signal }),
    ]);
    if (!bytesEqual(srcBytes, dstBytes)) {
      counts.update++;
      writes.push(entry);
    } else {
      counts.unchanged++;
    }
  }
}

async function buildPlan(config: PublicExportConfig, gitOptions?: GitExecOptions): Promise<ExportPlan> {
  const signal = gitOptions?.signal;
  const { realSource, realTarget, resolvedOrigin } = await validateTargetDirectory(
    config.sourceRoot,
    config.targetDir,
    config.targetRepo,
    gitOptions,
  );

  if (!config.allowDirty && await isWorktreeDirty(realSource, gitOptions)) {
    throw new Error(
      `Source repository '${realSource}' has uncommitted changes; commit or stash them, or set publicExport.allowDirty=true.`,
    );
  }

  const allTracked = await listTrackedEntries(realSource, gitOptions);
  const matchers = compileExcludeMatchers(config.excludeGlobs);
  const included: TrackedEntry[] = [];
  const excludedSubmodules: TrackedEntry[] = [];
  let excludedCount = 0;

  for (const entry of allTracked) {
    if (isExcluded(entry, matchers)) {
      excludedCount++;
      if (entry.mode === "160000") excludedSubmodules.push(entry);
    } else {
      included.push(entry);
    }
  }

  const { fileSizes, totalBytes } = await inspectSourceEntries(realSource, included, config, signal);
  await checkExcludedSubmodules(realSource, included, excludedSubmodules, gitOptions);

  const activeSubmodules = new Set(
    included.filter((entry) => entry.mode === "160000").map((entry) => entry.path),
  );
  const targetGitlinks = await listGitlinks(realTarget, gitOptions);
  const skippedSubmodules = new Set<string>([...activeSubmodules, ...targetGitlinks.keys()]);
  const targetEntries = await scanTargetTree(realTarget, skippedSubmodules, signal);

  const includedPaths = new Set(included.map((entry) => entry.path));
  const deletes: string[] = [];
  const submoduleDeletes: string[] = [];
  if (config.deleteExtra) {
    for (const relPath of targetEntries.keys()) {
      if (!includedPaths.has(relPath)) deletes.push(relPath);
    }
    for (const relPath of targetGitlinks.keys()) {
      if (!activeSubmodules.has(relPath)) submoduleDeletes.push(relPath);
    }
    deletes.sort();
    submoduleDeletes.sort();
  }
  const deletesSet = new Set(deletes);

  const counts: ExportCounts = {
    includedFiles: 0,
    includedSymlinks: 0,
    includedSubmodules: 0,
    excluded: excludedCount,
    add: 0,
    update: 0,
    unchanged: 0,
    delete: deletes.length,
    submodulesAdd: 0,
    submodulesUpdate: 0,
    submodulesUnchanged: 0,
    submodulesDelete: submoduleDeletes.length,
  };

  const writes: TrackedEntry[] = [];
  const submoduleWrites: SubmoduleWrite[] = [];

  for (const entry of included) {
    signal?.throwIfAborted();
    if (entry.mode === "160000") {
      await diffSubmodule(
        entry,
        realTarget,
        targetGitlinks,
        deletesSet,
        config.deleteExtra,
        counts,
        submoduleWrites,
      );
    } else {
      await diffFileOrSymlink(
        entry,
        realSource,
        realTarget,
        targetEntries,
        fileSizes,
        deletesSet,
        config.deleteExtra,
        counts,
        writes,
        signal,
      );
    }
  }

  return {
    sourceRoot: realSource,
    targetDir: realTarget,
    targetRepo: resolvedOrigin,
    totalBytes,
    counts,
    writes,
    deletes,
    submoduleWrites,
    submoduleDeletes,
    activeSubmodules,
  };
}

function toReport(mode: "plan" | "sync", plan: ExportPlan): ExportReport {
  return {
    mode,
    sourceRoot: plan.sourceRoot,
    targetDir: plan.targetDir,
    targetRepo: plan.targetRepo,
    totalBytes: plan.totalBytes,
    counts: plan.counts,
  };
}

export async function planExport(config: PublicExportConfig, gitOptions?: GitExecOptions): Promise<ExportReport> {
  const plan = await buildPlan(config, gitOptions);
  return toReport("plan", plan);
}

export async function syncExport(config: PublicExportConfig, gitOptions?: GitExecOptions): Promise<ExportReport> {
  const signal = gitOptions?.signal;
  const plan = await buildPlan(config, gitOptions);
  const emptyDeletes = new Set<string>();

  for (const relPath of plan.deletes) {
    signal?.throwIfAborted();
    await removeIfExists(join(plan.targetDir, relPath));
  }

  if (plan.submoduleDeletes.length > 0) {
    signal?.throwIfAborted();
    await removeGitlinksFromIndex(plan.targetDir, plan.submoduleDeletes, gitOptions);
    for (const relPath of plan.submoduleDeletes) {
      signal?.throwIfAborted();
      await verifySafeAncestors(plan.targetDir, relPath, emptyDeletes);
      await removeIfExists(join(plan.targetDir, relPath), { recursive: true });
    }
  }

  for (const entry of plan.writes) {
    signal?.throwIfAborted();
    const srcPath = join(plan.sourceRoot, entry.path);
    const parentRel = dirname(entry.path);
    await ensureSafeDir(plan.targetDir, parentRel);
    const dstPath = join(plan.targetDir, entry.path);

    const existing = await lstatIfExists(dstPath);
    if (existing) {
      if (existing.isDirectory && !existing.isSymlink) {
        await Deno.remove(dstPath, { recursive: true });
      } else if (existing.isSymlink || entry.mode === "120000") {
        await Deno.remove(dstPath);
      }
    }

    if (entry.mode === "120000") {
      const linkTarget = await Deno.readLink(srcPath);
      await Deno.symlink(linkTarget, dstPath);
    } else {
      const bytes = await Deno.readFile(srcPath, { signal });
      await writeBytesAtomic(dstPath, bytes, entry.mode === "100755", signal);
    }
  }

  for (const { entry, clearNonSubmoduleDir } of plan.submoduleWrites) {
    signal?.throwIfAborted();
    await verifySafeAncestors(plan.targetDir, entry.path, emptyDeletes);
    const dstPath = join(plan.targetDir, entry.path);
    const existing = await lstatIfExists(dstPath);
    if (existing) {
      if (!existing.isDirectory || existing.isSymlink) {
        await Deno.remove(dstPath);
      } else if (clearNonSubmoduleDir) {
        await Deno.remove(dstPath, { recursive: true });
      }
    }
    await ensureSafeDir(plan.targetDir, entry.path);
    await stageGitlink(plan.targetDir, entry.path, entry.sha, gitOptions);
  }

  if (config.deleteExtra) {
    await pruneEmptyDirectories(plan.targetDir, plan.activeSubmodules, signal);
  }

  return toReport("sync", plan);
}
