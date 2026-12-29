import { z } from "zod";
import { loadRepoToolConfigWithRoot, type Override } from "../lib/config.ts";

const directory = import.meta.dirname!;

const sectionSchema = z.strictObject({
  targetDir: z.string().trim().min(1).nullable(),
  targetRepo: z.string().trim().min(1).nullable(),
  excludeGlobs: z.array(z.string().trim().min(1)),
  allowDirty: z.boolean(),
  deleteExtra: z.boolean(),
  forbidLfsPointers: z.boolean(),
  maxFileSizeMb: z.number().positive().nullable(),
});

export type PublicExportConfig = z.infer<typeof sectionSchema> & {
  sourceRoot: string;
};

export async function loadConfig(
  profiles: string[] = [],
  overrides: Override[] = [],
): Promise<PublicExportConfig> {
  const { repoRoot, config } = await loadRepoToolConfigWithRoot({
    tool: "public-export",
    section: "publicExport",
    startDirectory: directory,
    profiles,
    overrides,
    schema: sectionSchema,
    pathAnchors: (root) => ({
      "publicExport.targetDir": root,
    }),
  });

  return {
    sourceRoot: repoRoot,
    ...config,
  };
}
