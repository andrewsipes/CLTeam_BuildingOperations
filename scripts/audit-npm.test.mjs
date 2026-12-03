import assert from "node:assert/strict";
import { test } from "node:test";
import { auditNpm } from "./audit-npm.mjs";

const throttled = {
  status: 1,
  stdout: "{ success: false }",
  stderr: "npm warn audit 429 Too Many Requests - POST https://example.invalid",
};

async function exercise(results) {
  let calls = 0;
  const delays = [];
  const output = [];
  const status = await auditNpm({
    run: () => {
      assert.ok(calls < results.length, "Unexpected additional audit attempt");
      return results[calls++];
    },
    wait: async (delay) => delays.push(delay),
    log: (message) => output.push(message),
  });
  return { status, calls, delays, output: output.join("\n") };
}

test("a successful audit completes without a retry", async () => {
  const result = await exercise([
    { status: 0, stdout: "found 0 vulnerabilities" },
  ]);
  assert.equal(result.status, 0);
  assert.equal(result.calls, 1);
  assert.deepEqual(result.delays, []);
});

test("HTTP 429 retries with backoff and preserves audit output", async () => {
  const result = await exercise([throttled, throttled, { status: 0 }]);
  assert.equal(result.status, 0);
  assert.equal(result.calls, 3);
  assert.deepEqual(result.delays, [15_000, 30_000]);
  assert.match(result.output, /Too Many Requests/);
  assert.match(result.output, /success: false/);
});

test("persistent throttling exhausts retries and fails closed", async () => {
  const result = await exercise(Array(4).fill(throttled));
  assert.equal(result.status, 1);
  assert.equal(result.calls, 4);
  assert.deepEqual(result.delays, [15_000, 30_000, 60_000]);
  assert.match(result.output, /dependency audit was not verified/);
});

test("vulnerability findings fail immediately without retrying", async () => {
  const result = await exercise([
    {
      status: 1,
      stdout: "high severity vulnerability; advisory 429",
      stderr: "",
    },
  ]);
  assert.equal(result.status, 1);
  assert.deepEqual(result.delays, []);
});

for (const status of [401, 500]) {
  test(`HTTP ${status} fails immediately without retrying`, async () => {
    const result = await exercise([
      {
        status: 2,
        stderr: `npm warn audit ${status} endpoint error`,
      },
    ]);
    assert.equal(result.status, 2);
    assert.deepEqual(result.delays, []);
  });
}

test("process errors fail explicitly without retrying", async () => {
  const result = await exercise([
    {
      status: null,
      error: new Error("spawn timed out"),
    },
  ]);
  assert.equal(result.status, 1);
  assert.deepEqual(result.delays, []);
  assert.match(result.output, /could not complete: spawn timed out/);
});

test("a terminated audit cannot be reported as successful", async () => {
  const result = await exercise([{ status: null, signal: "SIGTERM" }]);
  assert.equal(result.status, 1);
  assert.deepEqual(result.delays, []);
  assert.match(result.output, /terminated without a result/);
});
