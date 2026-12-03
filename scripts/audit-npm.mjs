import { spawnSync } from "node:child_process";
import { setTimeout } from "node:timers/promises";

const retryDelays = [15_000, 30_000, 60_000];

export async function auditNpm({
  run = () =>
    spawnSync("npm audit --audit-level=high", {
      shell: true,
      encoding: "utf8",
      timeout: 90_000,
    }),
  wait = setTimeout,
  log = console.log,
} = {}) {
  for (let attempt = 0; ; attempt++) {
    log(
      `Running npm audit (attempt ${attempt + 1}/${retryDelays.length + 1}).`,
    );
    const result = run();
    if (result.stdout) log(result.stdout);
    if (result.stderr) log(result.stderr);
    if (result.error) {
      log(`npm audit could not complete: ${result.error.message}`);
      return 1;
    }
    if (result.status === 0) return 0;
    if (result.status === null) {
      log(`npm audit terminated without a result (signal: ${result.signal}).`);
      return 1;
    }

    // npm's audit POST is not reliably covered by its normal fetch retries.
    if (
      !/\bnpm (?:warn|error) audit (?:E429|429)\b/i.test(result.stderr ?? "")
    ) {
      return result.status;
    }
    if (attempt === retryDelays.length) {
      log("npm audit remains rate-limited; dependency audit was not verified.");
      return result.status;
    }
    const delay = retryDelays[attempt];
    log(`Audit endpoint returned HTTP 429; retrying in ${delay / 1000}s.`);
    await wait(delay);
  }
}

if (import.meta.main) {
  process.exitCode = await auditNpm();
}
