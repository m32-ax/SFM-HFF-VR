import { assertEquals, assertRejects } from "@std/assert";
import { ensureDir } from "@std/fs/ensure-dir";
import { join } from "@std/path";
import type { PublicExportConfig } from "../config.ts";
import { planExport, syncExport } from "../exporter.ts";
import { listGitlinks, runGit } from "../git.ts";

const ORIGIN_URL = "git@example.com:org/public-repo.git";

async function initGitRepo(dir: string, originUrl?: string): Promise<void> {
  await ensureDir(dir);
  await runGit(dir, ["init", "-b", "master"]);
  await runGit(dir, ["config", "user.email", "test@example.com"]);
  await runGit(dir, ["config", "user.name", "Test"]);
  if (originUrl) {
    await runGit(dir, ["remote", "add", "origin", originUrl]);
  }
}

async function commitAll(dir: string, message: string): Promise<string> {
  await runGit(dir, ["add", "-A"]);
  await runGit(dir, ["commit", "-m", message]);
  const rev = await runGit(dir, ["rev-parse", "HEAD"]);
  return rev.stdout.trim();
}

function makeConfig(
  sourceRoot: string,
  targetDir: string | null,
  overrides: Partial<PublicExportConfig> = {},
): PublicExportConfig {
  return {
    sourceRoot,
    targetDir,
    targetRepo: ORIGIN_URL,
    excludeGlobs: ["original/files/**", "research/**"],
    allowDirty: false,
    deleteExtra: true,
    forbidLfsPointers: true,
    maxFileSizeMb: 50,
    ...overrides,
  };
}

Deno.test("syncExport mirrors tracked files, excludes globs, preserves modes/symlinks/submodules, and is idempotent", async () => {
  const root = await Deno.makeTempDir({ prefix: "public-export-sync-" });
  try {
    const subRepo = join(root, "sub-upstream");
    await initGitRepo(subRepo);
    await Deno.writeTextFile(join(subRepo, "lib.txt"), "submodule\n");
    const subSha = await commitAll(subRepo, "init sub");

    const source = join(root, "source");
    const target = join(root, "target");
    await initGitRepo(source);
    await initGitRepo(target, ORIGIN_URL);

    await Deno.writeTextFile(join(source, ".gitignore"), "ignored.tmp\n");
    await Deno.writeTextFile(join(source, "ignored.tmp"), "secret\n");
    await Deno.writeTextFile(join(source, "untracked.tmp"), "local\n");
    await Deno.writeTextFile(join(source, "README.md"), "# Public\n");
    await ensureDir(join(source, "original/files"));
    await Deno.writeTextFile(join(source, "original/files/game.bin"), "binary");
    await ensureDir(join(source, "research/exp"));
    await Deno.writeTextFile(join(source, "research/exp/notes.md"), "scratch");

    const scriptPath = join(source, "run.sh");
    await Deno.writeTextFile(scriptPath, "#!/usr/bin/env bash\necho ok\n");
    await Deno.chmod(scriptPath, 0o755);
    await Deno.symlink("README.md", join(source, "README.link"));

    await Deno.writeTextFile(
      join(source, ".gitmodules"),
      `[submodule "vendor/sub"]\n\tpath = vendor/sub\n\turl = ${subRepo}\n`,
    );
    await ensureDir(join(source, "vendor/sub"));
    await runGit(source, [
      "add",
      ".gitignore",
      "README.md",
      "original/files/game.bin",
      "research/exp/notes.md",
      "run.sh",
      "README.link",
      ".gitmodules",
    ]);
    await runGit(source, ["update-index", "--add", "--cacheinfo", "160000", subSha, "vendor/sub"]);
    await runGit(source, ["commit", "-m", "initial"]);

    // Pre-seed stale file and tracked dir/file where submodule vendor/sub will mount.
    await ensureDir(join(target, "stale/nested"));
    await Deno.writeTextFile(join(target, "stale/nested/old.txt"), "remove me");
    await ensureDir(join(target, "vendor/sub"));
    await Deno.writeTextFile(join(target, "vendor/sub/legacy.txt"), "old tracked file");
    await commitAll(target, "pre-existing target state");

    // Verify poisoned GIT_INDEX_FILE in hostEnv does not affect export.
    const poisonedEnv = { ...Deno.env.toObject(), GIT_INDEX_FILE: join(root, "does-not-exist-index") };
    const config = makeConfig(source, target, { allowDirty: true });
    const plan = await planExport(config, { hostEnv: poisonedEnv });
    assertEquals(plan.counts.excluded, 2);
    assertEquals(plan.counts.add, 5);
    assertEquals(plan.counts.delete, 1);
    assertEquals(plan.counts.submodulesAdd, 1);

    const first = await syncExport(config, { hostEnv: poisonedEnv });
    assertEquals(first.counts.add, 5);
    assertEquals(first.counts.delete, 1);
    assertEquals(first.counts.submodulesAdd, 1);

    assertEquals(await Deno.readTextFile(join(target, "README.md")), "# Public\n");
    assertEquals(await Deno.readLink(join(target, "README.link")), "README.md");
    const runStat = await Deno.lstat(join(target, "run.sh"));
    assertEquals(((runStat.mode ?? 0) & 0o111) !== 0, true);
    assertEquals((await listGitlinks(target)).get("vendor/sub"), subSha);
    await assertRejects(() => Deno.lstat(join(target, "vendor/sub/legacy.txt")), Deno.errors.NotFound);

    for (const missing of ["ignored.tmp", "untracked.tmp", "original", "research", "stale"]) {
      await assertRejects(() => Deno.lstat(join(target, missing)), Deno.errors.NotFound);
    }

    // Re-running sync must be a clean no-op.
    const second = await syncExport(config);
    assertEquals(second.counts.add, 0);
    assertEquals(second.counts.update, 0);
    assertEquals(second.counts.delete, 0);
    assertEquals(second.counts.submodulesAdd, 0);
    assertEquals(second.counts.submodulesUpdate, 0);
    assertEquals(second.counts.submodulesDelete, 0);
    assertEquals(second.counts.unchanged, 5);
    assertEquals(second.counts.submodulesUnchanged, 1);

    // Atomic write replaces read-only / hard-linked target file without mutating the other link.
    const externalLink = join(root, "hardlink-copy.md");
    await Deno.link(join(target, "README.md"), externalLink);
    await Deno.chmod(join(target, "README.md"), 0o444);
    await Deno.writeTextFile(join(source, "README.md"), "# Updated\n");
    await syncExport(config);
    assertEquals(await Deno.readTextFile(join(target, "README.md")), "# Updated\n");
    assertEquals(await Deno.readTextFile(externalLink), "# Public\n");

    // Simulate initialized submodule in target (contains nested .git + files) and verify clean removal.
    await ensureDir(join(target, "vendor/sub/.git"));
    await Deno.writeTextFile(join(target, "vendor/sub/.git/HEAD"), "ref: refs/heads/master\n");
    await Deno.writeTextFile(join(target, "vendor/sub/checked-out.txt"), "inside sub\n");

    const shrunk = await syncExport(makeConfig(source, target, {
      allowDirty: true,
      excludeGlobs: ["original/files/**", "research/**", "run.sh", "vendor/sub/**", ".gitmodules"],
    }));
    assertEquals(shrunk.counts.delete, 2);
    assertEquals(shrunk.counts.submodulesDelete, 1);
    assertEquals((await listGitlinks(target)).size, 0);
    await assertRejects(() => Deno.lstat(join(target, "run.sh")), Deno.errors.NotFound);
    await assertRejects(() => Deno.lstat(join(target, "vendor/sub")), Deno.errors.NotFound);
  } finally {
    await Deno.remove(root, { recursive: true });
  }
});

Deno.test("planExport enforces target boundaries, symlink-escape protection, collisions, and source guardrails", async () => {
  const root = await Deno.makeTempDir({ prefix: "public-export-guards-" });
  try {
    const source = join(root, "source");
    const target = join(root, "target");
    const nonGit = join(root, "plain-dir");
    const outside = join(root, "outside");
    await initGitRepo(source);
    await initGitRepo(target, ORIGIN_URL);
    await ensureDir(nonGit);
    await ensureDir(outside);

    await ensureDir(join(source, "dir"));
    await Deno.writeTextFile(join(source, "dir/file.txt"), "hello\n");
    await commitAll(source, "init");

    // Non-git target, subdirectory target, source == target, parent/child overlap, origin mismatch
    await assertRejects(
      () => planExport(makeConfig(source, nonGit, { targetRepo: null })),
      Error,
      "not a Git repository",
    );

    const subDir = join(target, "sub");
    await ensureDir(subDir);
    await assertRejects(
      () => planExport(makeConfig(source, subDir, { targetRepo: null })),
      Error,
      "must be the root of its Git repository",
    );

    await assertRejects(
      () => planExport(makeConfig(source, source, { targetRepo: null })),
      Error,
      "overlaps source repository",
    );

    const nestedTarget = join(source, "nested-repo");
    await initGitRepo(nestedTarget, ORIGIN_URL);
    await assertRejects(
      () => planExport(makeConfig(source, nestedTarget)),
      Error,
      "overlaps source repository",
    );
    await Deno.remove(nestedTarget, { recursive: true });

    await assertRejects(
      () => planExport(makeConfig(source, target, { targetRepo: "git@example.com:wrong/repo.git" })),
      Error,
      "origin mismatch",
    );

    // Symlink-escape rejection inside targetDir when deleteExtra is false
    await Deno.symlink(outside, join(target, "dir"));
    await assertRejects(
      () => syncExport(makeConfig(source, target, { deleteExtra: false })),
      Error,
      "Refusing to traverse symlinked ancestor 'dir'",
    );
    await assertRejects(() => Deno.lstat(join(outside, "file.txt")), Deno.errors.NotFound);
    await Deno.remove(join(target, "dir"));

    // File <-> directory collision rejected in planExport when deleteExtra is false
    await ensureDir(join(target, "dir/file.txt"));
    await assertRejects(
      () => planExport(makeConfig(source, target, { deleteExtra: false })),
      Error,
      "existing directory blocks it",
    );
    await Deno.remove(join(target, "dir"), { recursive: true });

    // Dirty worktree rejected when allowDirty is false
    await Deno.writeTextFile(join(source, "untracked.txt"), "dirty");
    await assertRejects(
      () => planExport(makeConfig(source, target)),
      Error,
      "uncommitted changes",
    );
    await Deno.remove(join(source, "untracked.txt"));

    // Excluded submodule still referenced in quoted .gitmodules path
    const subRepo = join(root, "quoted-sub");
    await initGitRepo(subRepo);
    await Deno.writeTextFile(join(subRepo, "a.txt"), "a\n");
    const subSha = await commitAll(subRepo, "init");
    await Deno.writeTextFile(
      join(source, ".gitmodules"),
      `[submodule "vendor/my sub"]\n\tpath = "vendor/my sub/" # comment\n\turl = ${subRepo}\n`,
    );
    await ensureDir(join(source, "vendor/my sub"));
    await runGit(source, ["add", ".gitmodules"]);
    await runGit(source, ["update-index", "--add", "--cacheinfo", "160000", subSha, "vendor/my sub"]);
    await runGit(source, ["commit", "-m", "add spaced submodule"]);
    await assertRejects(
      () => planExport(makeConfig(source, target, { excludeGlobs: ["vendor/**"] })),
      Error,
      "still referenced in exported .gitmodules",
    );

    // LFS pointer detection
    await Deno.writeTextFile(
      join(source, "asset.bin"),
      "version https://git-lfs.github.com/spec/v1\noid sha256:0000\nsize 10\n",
    );
    await commitAll(source, "add lfs pointer");
    await assertRejects(
      () => planExport(makeConfig(source, target)),
      Error,
      "Git LFS pointer detected",
    );

    // Oversized file detection
    await Deno.writeFile(join(source, "asset.bin"), new Uint8Array(2048));
    await commitAll(source, "add large file");
    await assertRejects(
      () => planExport(makeConfig(source, target, { maxFileSizeMb: 0.001 })),
      Error,
      "exceeds maxFileSizeMb",
    );
  } finally {
    await Deno.remove(root, { recursive: true });
  }
});
