import { spawnSync } from "node:child_process";
import { readFile, writeFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";

const source = new URL("../docs/openapi/v1.json", import.meta.url);
const target = new URL(
  "./src/generated/validation-messages.ts",
  import.meta.url,
);
const check = process.argv.includes("--check");
if (process.argv.slice(2).some((argument) => argument !== "--check")) {
  throw new Error("Supported argument: --check");
}
const contract = JSON.parse(await readFile(source, "utf8"));
const messages = contract["x-validation-messages"];
if (
  !messages ||
  typeof messages !== "object" ||
  Array.isArray(messages) ||
  !Object.keys(messages).length ||
  Object.values(messages).some((value) => typeof value !== "string" || !value)
) {
  throw new Error(
    "OpenAPI must declare the request-validation message policy.",
  );
}
const generated = `// Generated from OpenAPI x-validation-messages. Do not edit.\nexport const validationMessages = ${JSON.stringify(messages, null, 2)} as const;\n`;
const result = spawnSync(
  process.execPath,
  [
    fileURLToPath(
      new URL("./node_modules/openapi-typescript/bin/cli.js", import.meta.url),
    ),
    fileURLToPath(source),
    "-o",
    fileURLToPath(new URL("./src/generated/openapi.ts", import.meta.url)),
    ...(check ? ["--check"] : []),
  ],
  { stdio: "inherit" },
);
if (result.error) throw result.error;
if (result.status !== 0) process.exit(result.status ?? 1);
if (check) {
  if ((await readFile(target, "utf8")).replaceAll("\r\n", "\n") !== generated) {
    throw new Error(
      "Generated validation messages are stale. Run npm run api:generate.",
    );
  }
} else {
  await writeFile(target, generated);
}
