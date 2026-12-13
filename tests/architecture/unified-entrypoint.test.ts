import { spawn } from "node:child_process";
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const repositoryRoot = fileURLToPath(new URL("../../", import.meta.url));
const entrypoint = readFileSync(join(repositoryRoot, "infra/docker/entrypoint.sh"), "utf8");

/**
 * Stand-ins for the programs the entrypoint runs. Each records what happened to it in
 * `events`, so the tests observe the real script's process handling from the outside.
 */
const stubs: Record<string, string> = {
  chown: "",
  gosu: 'shift; exec "$@"',
  psql: "echo 1",
  pg_ctl: 'for action; do :; done; echo "postgres $action" >> "$EVENTS"',
  // Run the script's delays twenty times faster.
  sleep: `exec /bin/sleep "$(awk "BEGIN { print $1 / 20 }")"`,
  dotnet: `
case "$1" in *Worker.dll) name=worker ;; *) name=api ;; esac
echo "$name start" >> "$EVENTS"
if [ "$name" = worker ] && [ "$(grep -c "worker start" "$EVENTS")" = 1 ]; then eval "$FIRST_WORKER"; fi
trap 'echo "$name stop" >> "$EVENTS"; exit 7' TERM
if [ "$name" = api ]; then eval "$API"; fi
while :; do /bin/sleep 0.02; done`,
};

describe("unified container entrypoint", () => {
  let root: string;
  let processGroup: number | undefined;

  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), "prismedia-entrypoint-"));
    for (const directory of ["bin", "app/api", "app/worker", "data/postgres"]) {
      mkdirSync(join(root, directory), { recursive: true });
    }
    for (const [name, body] of Object.entries(stubs)) {
      writeFileSync(join(root, "bin", name), `#!/bin/sh\n${body}\n`);
      chmodSync(join(root, "bin", name), 0o755);
    }
    writeFileSync(join(root, "events"), "");
    writeFileSync(join(root, "data/postgres/PG_VERSION"), "16\n");
    writeFileSync(
      join(root, "entrypoint.sh"),
      entrypoint.replace(/(?<![\w.])\/(app|data|run)\b/g, `${root}/$1`),
    );
  });

  afterEach(() => {
    // Like the end of a container, take down whatever the entrypoint left running.
    try {
      if (processGroup) process.kill(-processGroup, "SIGKILL");
    } catch {
      // Nothing was left.
    }
    processGroup = undefined;
    rmSync(root, { recursive: true, force: true });
  });

  const events = () => readFileSync(join(root, "events"), "utf8").trim().split("\n");
  const count = (event: string) => events().filter((entry) => entry === event).length;

  /** Runs the entrypoint with optional shell snippets for the API and the worker's first launch. */
  function run(behavior: { api?: string; firstWorker?: string } = {}) {
    const container = spawn("sh", [join(root, "entrypoint.sh")], {
      stdio: "ignore",
      detached: true,
      env: {
        PATH: `${join(root, "bin")}:${process.env.PATH}`,
        EVENTS: join(root, "events"),
        API: behavior.api ?? "",
        FIRST_WORKER: behavior.firstWorker ?? "",
        PRISMEDIA_SECRET: "test",
        PRISMEDIA_VERSION: "0.0.0",
      },
    });
    processGroup = container.pid;
    const exitCode = new Promise<number | null>((resolve) => container.on("exit", resolve));
    return { container, exitCode };
  }

  /** Waits until the API and the given number of worker launches have been recorded. */
  async function waitUntilRunning(workerLaunches = 1) {
    await vi.waitFor(() => {
      expect(count("api start")).toBe(1);
      expect(count("worker start")).toBe(workerLaunches);
    }, { timeout: 4_000, interval: 20 });
    // The stubs install their signal handlers just after recording their launch.
    await new Promise((resolve) => setTimeout(resolve, 100));
  }

  it.each(["exit 0", "exit 23", "kill -KILL $$"])("restarts a worker that ends with %s", async (firstWorker) => {
    const { container, exitCode } = run({ firstWorker });
    await waitUntilRunning(2);
    container.kill("SIGTERM");
    await exitCode;

    expect(count("worker start")).toBe(2);
  });

  it.each(["SIGTERM", "SIGINT"] as const)("stops the API and worker before PostgreSQL on %s", async (signal) => {
    const { container, exitCode } = run();
    await waitUntilRunning();
    container.kill(signal);

    expect(await exitCode).toBe(7);
    expect(events().slice(3, 5).sort()).toEqual(["api stop", "worker stop"]);
    expect(events().slice(5)).toEqual(["postgres stop"]);
  });

  it("still stops PostgreSQL when the API does not react to the stop request", async () => {
    const { container, exitCode } = run({ api: "trap '' TERM" });
    await waitUntilRunning();
    container.kill("SIGTERM");

    expect(await exitCode).toBe(137);
    expect(events().at(-1)).toBe("postgres stop");
  });

  it("ends the container with the API's exit code when the API crashes", async () => {
    const { exitCode } = run({ api: "/bin/sleep 0.3; exit 23" });

    expect(await exitCode).toBe(23);
    expect(events().slice(-2)).toEqual(["worker stop", "postgres stop"]);
  });

  it("enforces a PostgreSQL-compatible data-directory mode immediately before startup", () => {
    const ownershipIndex = entrypoint.indexOf(
      'chown -R postgres:postgres "$PGDATA" /run/postgresql',
    );
    const permissionIndex = entrypoint.indexOf('chmod 0750 "$PGDATA"');
    const postgresStartIndex = entrypoint.search(/^gosu postgres pg_ctl .* start$/m);

    expect(ownershipIndex).toBeGreaterThanOrEqual(0);
    expect(permissionIndex).toBeGreaterThan(ownershipIndex);
    expect(postgresStartIndex).toBeGreaterThan(permissionIndex);
  });
});
