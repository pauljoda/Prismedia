#!/bin/sh
set -e

PGDATA="${PGDATA:-/data/postgres}"
CACHE_DIR="/data/cache"
SECRET_FILE="/data/.prismedia-secret"

# ── Shutdown ──────────────────────────────────────────────────────
# This script stays PID 1 for the life of the container, so stopping the container
# signals only this script. It stops the API and the worker first and PostgreSQL last;
# a container that ends any other way leaves the database to crash recovery.
#
# Docker kills the container 10 seconds after asking it to stop. The API and the worker
# share the first part of that time, so PostgreSQL always has the rest. By default .NET
# waits 30 seconds for open requests such as video streams and for running jobs; have it
# end them sooner and exit normally, so only a process that hangs is killed.
export DOTNET_SHUTDOWNTIMEOUTSECONDS=3
APP_STOP_SECONDS=6

# Ask a process to stop, and kill it if it is still running when its time is up.
stop_process() {
  kill -TERM "$1" 2>/dev/null || return 0
  (
    sleep "$APP_STOP_SECONDS"
    kill -KILL "$1" 2>/dev/null
  ) &
}

# Stop everything in order, then end the container with the API's exit code.
shut_down() {
  trap '' TERM INT
  echo "[prismedia] Stopping the API and background worker..."
  stop_process "$api_pid"
  stop_process "$worker_supervisor_pid"
  if [ -z "$api_exit_code" ]; then
    api_exit_code=0
    wait "$api_pid" || api_exit_code=$?
  fi
  if [ -n "$worker_supervisor_pid" ]; then wait "$worker_supervisor_pid" || true; fi

  echo "[prismedia] Stopping PostgreSQL..."
  gosu postgres pg_ctl -D "$PGDATA" -m fast -w stop ||
    echo "[prismedia] PostgreSQL did not stop cleanly."
  exit "$api_exit_code"
}

api_pid=""
worker_supervisor_pid=""
# Reported when the container is stopped before the API has started.
api_exit_code=143

# Until PostgreSQL runs there is nothing to shut down, and interrupting the first-time
# setup would leave it half done. Note the request and act on it before starting PostgreSQL.
stop_requested=""
trap 'stop_requested=1' TERM INT

# ── Ensure directories exist ──────────────────────────────────────
mkdir -p "$PGDATA" "$CACHE_DIR" /run/postgresql
chown -R postgres:postgres "$PGDATA" /run/postgresql

# ── Resolve or generate PRISMEDIA_SECRET ────────────────────────────
# Used by the API to encrypt plugin credentials (e.g. TMDB API keys) at rest.
# Prefer an explicit env var; otherwise persist a randomly generated secret in
# the data volume so plugin auth survives container recreation without making
# users provision one by hand.
if [ -z "$PRISMEDIA_SECRET" ]; then
  if [ -f "$SECRET_FILE" ]; then
    PRISMEDIA_SECRET="$(cat "$SECRET_FILE")"
  else
    echo "[prismedia] Generating new PRISMEDIA_SECRET for plugin credential encryption..."
    PRISMEDIA_SECRET="$(head -c 48 /dev/urandom | base64 | tr -d '\n/+=' | head -c 48)"
    umask 077
    printf '%s' "$PRISMEDIA_SECRET" > "$SECRET_FILE"
    chmod 600 "$SECRET_FILE"
  fi
fi
export PRISMEDIA_SECRET

# ── Resolve PRISMEDIA_VERSION ───────────────────────────────────────
# The root package.json is the build version's single source of truth. CI
# injects PRISMEDIA_VERSION as a build arg; builds that skip the arg (local
# and server-side hotfix builds) derive it here from the packaged manifest so
# the running app never reports a placeholder version.
if [ -z "$PRISMEDIA_VERSION" ]; then
  PRISMEDIA_VERSION="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' /app/package.json | head -n 1)"
  echo "[prismedia] PRISMEDIA_VERSION not provided at build time; using ${PRISMEDIA_VERSION} from package.json"
fi
export PRISMEDIA_VERSION

# ── Initialize PostgreSQL if fresh ────────────────────────────────
if [ ! -f "$PGDATA/PG_VERSION" ]; then
  echo "[prismedia] Initializing PostgreSQL database..."
  gosu postgres initdb -D "$PGDATA" --auth=trust --encoding=UTF8

  # Configure for local-only access
  cat > "$PGDATA/pg_hba.conf" <<CONF
local   all   all                 trust
host    all   all   127.0.0.1/32  trust
host    all   all   ::1/128       trust
CONF

  # Tune for embedded single-user usage. max_connections leaves enough room
  # for the .NET API, worker, and EF migration/runtime pools.
  cat >> "$PGDATA/postgresql.conf" <<CONF
listen_addresses = '127.0.0.1'
unix_socket_directories = '/run/postgresql'
shared_buffers = 128MB
work_mem = 4MB
max_connections = 120
logging_collector = off
log_destination = 'stderr'
CONF
fi

# Raise max_connections on EXISTING volumes too: the initdb block above only runs once, so
# volumes created when the template said 40 kept it forever — and the API + worker pools
# together could exceed that under a job burst, 500ing every request with "too many clients".
if grep -q "^max_connections" "$PGDATA/postgresql.conf" 2>/dev/null; then
  sed -i 's/^max_connections.*/max_connections = 120/' "$PGDATA/postgresql.conf"
else
  echo "max_connections = 120" >> "$PGDATA/postgresql.conf"
fi

# ── Start PostgreSQL ──────────────────────────────────────────────
# PostgreSQL refuses group-writable data directories. Reassert the mode at the
# last possible moment because host ACLs can widen their effective mask while
# the bind-mounted data volume is in use.
chmod 0750 "$PGDATA"
trap shut_down TERM INT
if [ -n "$stop_requested" ]; then exit 143; fi
echo "[prismedia] Starting PostgreSQL..."
gosu postgres pg_ctl -D "$PGDATA" -l /data/postgres/log -w -t 30 start

# Create database if it doesn't exist
gosu postgres psql -h 127.0.0.1 -tc "SELECT 1 FROM pg_database WHERE datname = 'prismedia'" | grep -q 1 || \
  gosu postgres createdb -h 127.0.0.1 prismedia

# Note: the .NET API owns and applies database migrations on startup. The worker
# waits for the database to be reachable and migrated before processing jobs.

# ── Start worker (supervised, auto-restarting) ────────────────────
# The worker waits for the database before processing jobs, but if it ever exits
# (an unrecoverable startup wait, a crash, or an OOM kill) we restart it so the
# background queue self-heals without requiring a full container restart. A short
# backoff avoids a tight crash loop while the cause clears.
echo "[prismedia] Starting background worker (supervised)..."
(
  # On shutdown, stop whatever the loop started last and leave without restarting it.
  trap 'worker_pid=$!; stop_process "$worker_pid"; wait "$worker_pid" || true; exit 0' TERM
  # Run from the worker's own directory so its content root contains its packaged
  # appsettings.json (logging thresholds); started from /app they are silently skipped.
  cd /app/worker
  while true; do
    worker_exit_code=0
    # The worker runs in the background because the shell acts on a signal while it
    # waits, but not while a foreground command runs.
    DATABASE_URL="postgresql://postgres@127.0.0.1:5432/prismedia" \
    PRISMEDIA_CACHE_DIR="$CACHE_DIR" \
    PRISMEDIA_DATA_DIR="/data" \
    PRISMEDIA_SECRET="$PRISMEDIA_SECRET" \
      dotnet /app/worker/Prismedia.Worker.dll &
    # The entrypoint uses set -e for startup. Handle a worker failure explicitly so
    # a crash or signal does not also terminate the supervisor subshell.
    wait $! || worker_exit_code=$?
    echo "[prismedia] Worker exited (code $worker_exit_code). Restarting in 3s..."
    sleep 3 &
    wait $!
  done
) &
worker_supervisor_pid=$!

# ── Start .NET API (keeps container alive) ────────────────────────
echo "[prismedia] Starting .NET API and web frontend on port 8008..."
echo "[prismedia] Ready — http://localhost:8008"
# Run from the API's own directory so its content root contains its packaged
# appsettings.json; started from /app the logging configuration is silently skipped.
cd /app/api
env \
  DATABASE_URL="postgresql://postgres@127.0.0.1:5432/prismedia" \
  PRISMEDIA_CACHE_DIR="$CACHE_DIR" \
  PRISMEDIA_DATA_DIR="/data" \
  PRISMEDIA_SECRET="$PRISMEDIA_SECRET" \
  PRISMEDIA_STATIC_WEB_ROOT="${PRISMEDIA_STATIC_WEB_ROOT:-/app/wwwroot}" \
  PUBLIC_APP_URL="http://localhost:8008" \
  PUBLIC_API_URL="/api" \
  ASPNETCORE_URLS="${ASPNETCORE_URLS:-http://0.0.0.0:8008}" \
  dotnet /app/api/Prismedia.Api.dll &
api_pid=$!
api_exit_code=""

# The container lives as long as the API. If the API ends on its own, whether it crashed
# or is restarting to apply a database restore, stop the rest and end the container too.
wait "$api_pid" && api_exit_code=0 || api_exit_code=$?
shut_down
