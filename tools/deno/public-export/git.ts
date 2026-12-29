import { relativePathSchema, toPosix } from "../lib/paths.ts";

export type GitFileMode = "100644" | "100755" | "120000" | "160000";

export interface TrackedEntry {
  mode: GitFileMode;
  sha: string;
  path: string;
}

export interface GitExecOptions {
  hostEnv?: Readonly<Record<string, string>>;
  signal?: AbortSignal;
}

interface GitResult {
  code: number;
  stdout: string;
  stderr: string;
}

const VALID_MODES = new Set<string>(["100644", "100755", "120000", "160000"]);
const STRIPPED_GIT_ENV_KEYS = new Set<string>([
  "GIT_DIR",
  "GIT_WORK_TREE",
  "GIT_INDEX_FILE",
  "GIT_COMMON_DIR",
  "GIT_OBJECT_DIRECTORY",
  "GIT_ALTERNATE_OBJECT_DIRECTORIES",
]);
const decoder = new TextDecoder();

function sanitizeGitEnv(hostEnv: Readonly<Record<string, string>>): Record<string, string> {
  const env: Record<string, string> = {};
  for (const [key, value] of Object.entries(hostEnv)) {
    if (!STRIPPED_GIT_ENV_KEYS.has(key)) {
      env[key] = value;
    }
  }
  return env;
}

function validateTrackedPath(path: string): string {
  const parsed = relativePathSchema.safeParse(path);
  if (!parsed.success || parsed.data !== path) {
    throw new Error(`Unsafe tracked path '${path}'.`);
  }
  if (path.split("/").some((segment) => segment.toLowerCase() === ".git")) {
    throw new Error(`Refusing tracked path containing '.git' segment: '${path}'.`);
  }
  return path;
}

export async function runGit(
  cwd: string,
  args: readonly string[],
  options: GitExecOptions & { allowFailure?: boolean } = {},
): Promise<GitResult> {
  const envOptions = options.hostEnv ? { clearEnv: true, env: sanitizeGitEnv(options.hostEnv) } : {};
  const output = await new Deno.Command("git", {
    cwd,
    args: [...args],
    stdin: "null",
    stdout: "piped",
    stderr: "piped",
    signal: options.signal,
    ...envOptions,
  }).output();

  const stdout = decoder.decode(output.stdout);
  const stderr = decoder.decode(output.stderr);
  if (output.code !== 0 && !options.allowFailure) {
    const detail = stderr.trim() || stdout.trim() || `exit code ${output.code}`;
    throw new Error(`git ${args.join(" ")} failed in ${cwd}: ${detail}`);
  }
  return { code: output.code, stdout, stderr };
}

export async function isWorktreeDirty(repoRoot: string, options?: GitExecOptions): Promise<boolean> {
  const result = await runGit(repoRoot, ["status", "--porcelain=v1"], options);
  return result.stdout.trim().length > 0;
}

export async function getGitTopLevel(directory: string, options?: GitExecOptions): Promise<string | null> {
  const result = await runGit(directory, ["rev-parse", "--show-toplevel"], { ...options, allowFailure: true });
  if (result.code !== 0) return null;
  const topLevel = result.stdout.trim();
  return topLevel.length > 0 ? topLevel : null;
}

export async function getOriginUrl(repoRoot: string, options?: GitExecOptions): Promise<string | null> {
  const result = await runGit(repoRoot, ["remote", "get-url", "origin"], { ...options, allowFailure: true });
  if (result.code !== 0) return null;
  const url = result.stdout.trim();
  return url.length > 0 ? url : null;
}

export async function listGitmodulesPaths(repoRoot: string, options?: GitExecOptions): Promise<Set<string>> {
  const result = await runGit(
    repoRoot,
    ["config", "--file", ".gitmodules", "--null", "--get-regexp", "^submodule\\..*\\.path$"],
    { ...options, allowFailure: true },
  );
  if (result.code === 1) return new Set();
  if (result.code !== 0) {
    const detail = result.stderr.trim() || result.stdout.trim() || `exit code ${result.code}`;
    throw new Error(`Failed to parse .gitmodules in ${repoRoot}: ${detail}`);
  }

  const paths = new Set<string>();
  for (const record of result.stdout.split("\0")) {
    if (record.length === 0) continue;
    const newlineIndex = record.indexOf("\n");
    if (newlineIndex < 0) continue;
    const rawValue = record.slice(newlineIndex + 1).trim();
    if (rawValue.length > 0) {
      paths.add(toPosix(rawValue).replace(/\/+$/, ""));
    }
  }
  return paths;
}

export async function listTrackedEntries(repoRoot: string, options?: GitExecOptions): Promise<TrackedEntry[]> {
  const result = await runGit(repoRoot, ["ls-files", "-s", "-z"], options);
  if (result.stdout.length === 0) return [];

  const entries: TrackedEntry[] = [];
  for (const record of result.stdout.split("\0")) {
    if (record.length === 0) continue;
    const tabIndex = record.indexOf("\t");
    if (tabIndex < 0) {
      throw new Error(`Unexpected git ls-files record in ${repoRoot}: ${record}`);
    }
    const header = record.slice(0, tabIndex).split(" ");
    const path = record.slice(tabIndex + 1);
    if (header.length !== 3) {
      throw new Error(`Unexpected git ls-files header in ${repoRoot}: ${record}`);
    }
    const [mode, sha, stage] = header;
    if (stage !== "0") {
      throw new Error(`Unmerged index entry (stage ${stage}) for '${path}'; resolve conflicts first.`);
    }
    if (!VALID_MODES.has(mode)) {
      throw new Error(`Unsupported git file mode '${mode}' for '${path}'.`);
    }
    entries.push({ mode: mode as GitFileMode, sha, path: validateTrackedPath(path) });
  }
  return entries;
}

export async function listGitlinks(repoRoot: string, options?: GitExecOptions): Promise<Map<string, string>> {
  const entries = await listTrackedEntries(repoRoot, options);
  const links = new Map<string, string>();
  for (const entry of entries) {
    if (entry.mode === "160000") {
      links.set(entry.path, entry.sha);
    }
  }
  return links;
}

export async function stageGitlink(
  repoRoot: string,
  path: string,
  sha: string,
  options?: GitExecOptions,
): Promise<void> {
  await runGit(repoRoot, ["update-index", "--add", "--replace", "--cacheinfo", "160000", sha, path], options);
}

export async function removeGitlinksFromIndex(
  repoRoot: string,
  paths: readonly string[],
  options?: GitExecOptions,
): Promise<void> {
  if (paths.length === 0) return;
  await runGit(repoRoot, ["update-index", "--force-remove", "--", ...paths], options);
}
