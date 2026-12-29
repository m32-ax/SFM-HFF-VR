import { join } from "@std/path";
import { removeIfExists } from "../lib/paths.ts";

export interface TargetEntry {
  kind: "file" | "symlink";
  size: number;
  executable: boolean;
}

function isExecutableMode(mode: number | null): boolean {
  return mode !== null && (mode & 0o111) !== 0;
}

function isProtectedMount(relPath: string, skippedSubmodules: ReadonlySet<string>): boolean {
  return relPath === ".git" || skippedSubmodules.has(relPath);
}

export async function lstatIfExists(path: string): Promise<Deno.FileInfo | null> {
  try {
    return await Deno.lstat(path);
  } catch (error) {
    if (error instanceof Deno.errors.NotFound || error instanceof Deno.errors.NotADirectory) {
      return null;
    }
    throw error;
  }
}

export async function isDirectoryNonEmpty(path: string): Promise<boolean> {
  for await (const _ of Deno.readDir(path)) {
    return true;
  }
  return false;
}

export async function verifySafeAncestors(
  targetRoot: string,
  relPath: string,
  deletesSet: ReadonlySet<string>,
): Promise<boolean> {
  const parts = relPath.split("/");
  let current = targetRoot;
  let rel = "";

  for (let i = 0; i < parts.length - 1; i++) {
    const part = parts[i];
    rel = rel ? `${rel}/${part}` : part;
    current = join(current, part);
    const info = await lstatIfExists(current);
    if (!info) return true;
    if (info.isSymlink) {
      if (deletesSet.has(rel)) return false;
      throw new Error(`Refusing to traverse symlinked ancestor '${rel}' inside target repository.`);
    }
    if (!info.isDirectory) {
      if (deletesSet.has(rel)) return false;
      throw new Error(`Cannot place '${relPath}': ancestor '${rel}' is a file (set deleteExtra: true to replace).`);
    }
  }
  return true;
}

export async function ensureSafeDir(targetRoot: string, relDir: string): Promise<string> {
  if (!relDir || relDir === ".") return targetRoot;
  let current = targetRoot;
  let rel = "";

  for (const part of relDir.split("/")) {
    rel = rel ? `${rel}/${part}` : part;
    current = join(current, part);
    const info = await lstatIfExists(current);
    if (!info) {
      await Deno.mkdir(current);
      continue;
    }
    if (info.isSymlink) {
      throw new Error(`Refusing to traverse symlinked directory '${rel}' inside target repository.`);
    }
    if (!info.isDirectory) {
      throw new Error(`Cannot create directory '${relDir}': '${rel}' is not a directory.`);
    }
  }
  return current;
}

export async function writeBytesAtomic(
  path: string,
  bytes: Uint8Array,
  executable: boolean,
  signal?: AbortSignal,
): Promise<void> {
  const temporaryPath = `${path}.${crypto.randomUUID()}.tmp`;
  try {
    await Deno.writeFile(temporaryPath, bytes, { createNew: true, signal });
    if (Deno.build.os !== "windows") {
      await Deno.chmod(temporaryPath, executable ? 0o755 : 0o644);
    }
    await Deno.rename(temporaryPath, path);
  } catch (error) {
    await removeIfExists(temporaryPath).catch(() => {});
    throw error;
  }
}

export async function scanTargetTree(
  targetRoot: string,
  skippedSubmodules: ReadonlySet<string>,
  signal?: AbortSignal,
  relativeDir = "",
  results = new Map<string, TargetEntry>(),
): Promise<Map<string, TargetEntry>> {
  const absoluteDir = relativeDir ? join(targetRoot, relativeDir) : targetRoot;
  for await (const item of Deno.readDir(absoluteDir)) {
    signal?.throwIfAborted();
    const relPath = relativeDir ? `${relativeDir}/${item.name}` : item.name;
    if (isProtectedMount(relPath, skippedSubmodules)) continue;

    const fullPath = join(targetRoot, relPath);
    const info = await Deno.lstat(fullPath);
    if (info.isSymlink) {
      results.set(relPath, { kind: "symlink", size: info.size, executable: false });
    } else if (info.isDirectory) {
      await scanTargetTree(targetRoot, skippedSubmodules, signal, relPath, results);
    } else if (info.isFile) {
      results.set(relPath, {
        kind: "file",
        size: info.size,
        executable: isExecutableMode(info.mode),
      });
    }
  }
  return results;
}

export async function pruneEmptyDirectories(
  targetRoot: string,
  skippedSubmodules: ReadonlySet<string>,
  signal?: AbortSignal,
  relativeDir = "",
): Promise<boolean> {
  const absoluteDir = relativeDir ? join(targetRoot, relativeDir) : targetRoot;
  let hasEntries = false;

  for await (const item of Deno.readDir(absoluteDir)) {
    signal?.throwIfAborted();
    const relPath = relativeDir ? `${relativeDir}/${item.name}` : item.name;
    if (isProtectedMount(relPath, skippedSubmodules)) {
      hasEntries = true;
      continue;
    }

    const fullPath = join(targetRoot, relPath);
    const info = await Deno.lstat(fullPath);
    if (info.isDirectory && !info.isSymlink) {
      const childEmpty = await pruneEmptyDirectories(targetRoot, skippedSubmodules, signal, relPath);
      if (childEmpty) {
        await Deno.remove(fullPath);
      } else {
        hasEntries = true;
      }
    } else {
      hasEntries = true;
    }
  }

  return !hasEntries;
}
