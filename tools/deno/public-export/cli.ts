import { parseCommonCli, runCli, withSignalAbort } from "../lib/cli.ts";
import { loadConfig } from "./config.ts";
import { planExport, syncExport } from "./exporter.ts";

const usage = `Usage: deno task run [plan|sync] [options]

Mirror Git-tracked repository files into a sanitized public Git repository,
excluding configured globs while preserving executable bits, symlinks, and
submodule gitlinks.

Commands:
  plan                  Preview export counts and validate guardrails (default)
  sync                  Apply changes to publicExport.targetDir without committing

Options:
  --config <path>       Configuration file layered over appsettings.yaml (repeatable)
  --set <path=value>    Override a configuration value (repeatable, YAML values)
  -h, --help            Show this help`;

const COMMANDS = ["plan", "sync"] as const;

if (import.meta.main) {
  Deno.exitCode = await runCli(
    "public-export",
    usage,
    async (logger) => {
      const cli = parseCommonCli(Deno.args, { commands: COMMANDS, defaultCommand: "plan" });
      if (cli.help) {
        console.log(usage);
        return 0;
      }

      const config = await loadConfig(cli.configs, cli.overrides);
      const command = cli.command ?? "plan";
      const hostEnv = Deno.env.toObject();
      const report = await withSignalAbort(
        logger,
        (signal) =>
          command === "sync" ? syncExport(config, { hostEnv, signal }) : planExport(config, { hostEnv, signal }),
      );

      console.log(JSON.stringify(report, null, 2));
      logger.info(
        `${command}: +${report.counts.add} ~${report.counts.update} -${report.counts.delete} files, ` +
          `submodules +${report.counts.submodulesAdd} ~${report.counts.submodulesUpdate} -${report.counts.submodulesDelete}, ` +
          `excluded ${report.counts.excluded}.`,
      );
      return 0;
    },
    2,
  );
}
