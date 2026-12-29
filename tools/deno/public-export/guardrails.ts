import { globToRegExp, join } from "@std/path";
import { isWithin, toPosix } from "../lib/paths.ts";
import type { PublicExportConfig } from "./config.ts";
import { getGitTopLevel, getOriginUrl, type GitExecOptions, listGitmodulesPaths, type TrackedEntry } from "./git.ts";

const LFS_POINTER_PREFIX_BYTES = new TextEncoder().encode("version https://git-lfs.github.com/spec/v1");
const LFS_POINTER_MAX_BYTES = 1024;
const BYTES_PER_MIB = 1024 * 1024;

export interface ValidatedTarget {
  realSource: string;
  realTarget: string;
  resolvedOrigin: string | null;
}

export function compileExcludeMatchers(patterns: readonly string[]): RegExp[] {
  return patterns.map((pattern) => globToRegExp(toPosix(pattern), { extended: true, globstar: true }));
}

export function isExcluded(entry: TrackedEntry, matchers: readonly RegExp[]): boolean {
  for (const regex of matchers) {
    if (regex.test(entry.path)) return true;
    if (entry.mode === "160000" && regex.test(`${entry.path}/`)) return true;
  }
  return false;
}

function hasLfsPointerPrefix(bytes: Uint8Array): boolean {
  if (bytes.length < LFS_POINTER_PREFIX_BYTES.length + 1) return false;
  for (let i = 0; i < LFS_POINTER_PREFIX_BYTES.length; i++) {
    if (bytes[i] !== LFS_POINTER_PREFIX_BYTES[i]) return false;
  }
  const next = bytes[LFS_POINTER_PREFIX_BYTES.length];
  return next === 0x0a || (next === 0x0d && bytes[LFS_POINTER_PREFIX_BYTES.length + 1] === 0x0a);
}

export async function validateTargetDirectory(
  sourceRoot: string,
  targetDir: string | null,
  targetRepo: string | null,
  gitOptions?: GitExecOptions,
): Promise<ValidatedTarget> {
  if (!targetDir) {
    throw new Error(
      "publicExport.targetDir is not configured; set it in config/public-export.local.yaml or via --set publicExport.targetDir=<path>.",
    );
  }

  let targetStat: Deno.FileInfo;
  try {
    targetStat = await Deno.stat(targetDir);
  } catch (error) {
    if (error instanceof Deno.errors.NotFound) {
      throw new Error(`Target directory does not exist: ${targetDir}`);
    }
    throw error;
  }
  if (!targetStat.isDirectory) {
    throw new Error(`Target path is not a directory: ${targetDir}`);
  }

  const realSource = await Deno.realPath(sourceRoot);
  const realTarget = await Deno.realPath(targetDir);

  if (realTarget === realSource || isWithin(realSource, realTarget) || isWithin(realTarget, realSource)) {
    throw new Error(`Target directory '${realTarget}' overlaps source repository '${realSource}'.`);
  }

  const topLevel = await getGitTopLevel(realTarget, gitOptions);
  if (!topLevel) {
    throw new Error(`Target directory is not a Git repository: ${realTarget}`);
  }
  const realTopLevel = await Deno.realPath(topLevel);
  if (realTopLevel !== realTarget) {
    throw new Error(
      `Target directory '${realTarget}' must be the root of its Git repository (found root '${realTopLevel}').`,
    );
  }

  const resolvedOrigin = await getOriginUrl(realTarget, gitOptions);
  if (targetRepo !== null) {
    if (!resolvedOrigin) {
      throw new Error(`Target repository '${realTarget}' has no 'origin' remote (expected '${targetRepo}').`);
    }
    if (resolvedOrigin !== targetRepo) {
      throw new Error(
        `Target repository origin mismatch in '${realTarget}': expected '${targetRepo}', got '${resolvedOrigin}'.`,
      );
    }
  }

  return { realSource, realTarget, resolvedOrigin };
}

export async function inspectSourceEntries(
  sourceRoot: string,
  entries: readonly TrackedEntry[],
  config: PublicExportConfig,
  signal?: AbortSignal,
): Promise<{ fileSizes: Map<string, number>; totalBytes: number }> {
  const maxBytes = config.maxFileSizeMb !== null ? config.maxFileSizeMb * BYTES_PER_MIB : null;
  const fileSizes = new Map<string, number>();
  const violations: string[] = [];
  let totalBytes = 0;

  for (const entry of entries) {
    signal?.throwIfAborted();
    if (entry.mode === "160000") continue;

    const sourcePath = join(sourceRoot, entry.path);
    let info: Deno.FileInfo;
    try {
      info = await Deno.lstat(sourcePath);
    } catch (error) {
      if (error instanceof Deno.errors.NotFound || error instanceof Deno.errors.NotADirectory) {
        violations.push(`Tracked entry is missing on disk: ${entry.path}`);
        continue;
      }
      throw error;
    }

    if (entry.mode === "120000") {
      if (!info.isSymlink) {
        violations.push(`Tracked symlink is not a symlink on disk: ${entry.path}`);
      }
      continue;
    }

    if (!info.isFile) {
      violations.push(`Tracked regular file is not a regular file on disk: ${entry.path}`);
      continue;
    }

    fileSizes.set(entry.path, info.size);
    totalBytes += info.size;

    if (maxBytes !== null && info.size > maxBytes) {
      const mib = (info.size / BYTES_PER_MIB).toFixed(2);
      violations.push(`File exceeds maxFileSizeMb (${config.maxFileSizeMb} MiB): ${entry.path} (${mib} MiB)`);
    }

    if (
      config.forbidLfsPointers &&
      info.size >= LFS_POINTER_PREFIX_BYTES.length + 1 &&
      info.size <= LFS_POINTER_MAX_BYTES
    ) {
      const bytes = await Deno.readFile(sourcePath, { signal });
      if (hasLfsPointerPrefix(bytes)) {
        violations.push(`Git LFS pointer detected in exported set: ${entry.path}`);
      }
    }
  }

  if (violations.length > 0) {
    throw new Error(`Export guardrails failed (${violations.length} issue(s)):\n- ${violations.join("\n- ")}`);
  }

  return { fileSizes, totalBytes };
}

export async function checkExcludedSubmodules(
  sourceRoot: string,
  included: readonly TrackedEntry[],
  excludedSubmodules: readonly TrackedEntry[],
  gitOptions?: GitExecOptions,
): Promise<void> {
  if (excludedSubmodules.length === 0) return;
  if (!included.some((entry) => entry.path === ".gitmodules")) return;

  const referenced = await listGitmodulesPaths(sourceRoot, gitOptions);
  const broken = excludedSubmodules
    .map((entry) => entry.path)
    .filter((path) => referenced.has(path));

  if (broken.length > 0) {
    throw new Error(
      `Excluded submodule(s) are still referenced in exported .gitmodules: ${broken.join(", ")}.`,
    );
  }
}
