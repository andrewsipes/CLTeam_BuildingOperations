#!/usr/bin/env bash
set -euo pipefail

usage() {
    printf 'Usage: %s [--bootstrap | --ensure-local-admin] [--seed] [--offline-frontend | --published-images] [--project-name NAME]\n' "$0"
}

fail() { printf '%s\n' "$*" >&2; exit 1; }

bootstrap=false
ensure_local_admin=false
seed=false
offline_frontend=false
published_images=false
project_name=clteam-building-operations
while (($#)); do
    case "$1" in
        --bootstrap) bootstrap=true ;;
        --ensure-local-admin) ensure_local_admin=true ;;
        --seed) seed=true ;;
        --offline-frontend) offline_frontend=true ;;
        --published-images) published_images=true ;;
        --project-name)
            (($# > 1)) || fail '--project-name requires a name.'
            project_name=$2
            shift
            ;;
        --help|-h) usage; exit 0 ;;
        *) usage >&2; fail "Unknown option: $1" ;;
    esac
    shift
done
[[ $project_name =~ ^[a-z0-9][a-z0-9_-]*$ ]] || fail 'Invalid Compose project name.'
if $bootstrap && $ensure_local_admin; then
    fail 'Choose either --bootstrap or --ensure-local-admin, not both.'
fi
if $offline_frontend && $published_images; then
    fail '--offline-frontend builds from source and cannot be combined with --published-images.'
fi

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
env_file="$root/.env"
if [[ ! -f $env_file ]]; then
    cp -- "$root/.env.example" "$env_file"
    fail "Created $env_file. Set MSSQL_SA_PASSWORD and MSSQL_APP_PASSWORD; set DEMO_PASSWORD for --seed, and configure local bootstrap or Entra as needed. Then run this command again."
fi

command -v docker >/dev/null || fail 'Install/start Rancher Desktop with dockerd (moby) and its Docker CLI integration.'
command -v curl >/dev/null || fail 'curl is required for the website readiness check.'
engine=$(docker info --format '{{.OperatingSystem}}|{{.Name}}' 2>/dev/null) ||
    fail 'Cannot connect to Rancher Desktop. Start it with dockerd (moby) and select its Docker endpoint.'
case "${engine,,}" in
    *docker\ desktop*) fail 'Docker Desktop is not supported. Select the Rancher Desktop Docker endpoint.' ;;
    *rancher*) ;;
    *) fail 'The selected engine is not identifiable as Rancher Desktop. No containers were started.' ;;
esac

cert_file="$root/artifacts/https/localhost.pem"
key_file="$root/artifacts/https/localhost-key.pem"
if [[ ! -f $cert_file || ! -r $cert_file || ! -s $cert_file ||
      ! -f $key_file || ! -r $key_file || ! -s $key_file ]]; then
    fail "The API service requires a readable certificate and key in $root/artifacts/https. From that worktree root, run: pwsh -NoProfile -File scripts/Initialize-LocalHttps.ps1"
fi

compose=(docker compose --project-directory "$root" --env-file "$env_file" --project-name "$project_name")
if $published_images; then
    compose+=(-f "$root/docker-compose.yaml" -f "$root/docker-compose.release.yaml")
fi
"${compose[@]}" config --quiet || fail 'Compose configuration is invalid. Correct .env and retry.'
if $bootstrap || $ensure_local_admin; then
    command -v python3 >/dev/null || fail 'Python 3 is required to validate admin provisioning settings.'
    "${compose[@]}" config --format json | python3 -c '
import json
import sys
import uuid

try:
    settings = json.load(sys.stdin)["services"]["backend"]["environment"]
except (ValueError, KeyError, TypeError):
    sys.exit("Could not resolve the Compose configuration. Correct .env and retry.")

local = settings.get("Auth__Mode") == "Local"
if sys.argv[1] == "true":
    if not local or (settings.get("ASPNETCORE_ENVIRONMENT") or "").lower() != "development":
        sys.exit("--ensure-local-admin requires AUTH_MODE=Local and ASPNETCORE_ENVIRONMENT=Development.")
elif local:
    password = settings.get("LocalAdmin__Password") or ""
    if not 12 <= len(password.encode("utf-16-le")) // 2 <= 128:
        sys.exit("Bootstrap requires LOCAL_ADMIN_PASSWORD with 12-128 characters in .env.")
else:
    try:
        object_id = uuid.UUID((settings.get("Bootstrap__AdminObjectId") or "").strip().strip("()"))
        if object_id.int == 0:
            raise ValueError()
    except ValueError:
        sys.exit("Bootstrap requires BOOTSTRAP_ADMIN_OBJECT_ID in .env (the administrator user object ID).")
' "$ensure_local_admin"
fi

deploy_failure="Deployment did not become healthy. Inspect: docker compose --project-name $project_name logs --tail 100"
if $published_images; then
    printf '%s\n' 'Pulling tagged images and starting the website, API, and SQL Server on Rancher Desktop...'
    "${compose[@]}" up --no-build --pull always --wait --wait-timeout 180 ||
        fail "Published-image deployment did not become healthy. Check registry access and image tags. $deploy_failure"
elif $offline_frontend; then
    printf '%s\n' 'Building and starting the website, API, and SQL Server on Rancher Desktop...'
    COMPOSE_PROJECT_NAME="$project_name" bash "$root/scripts/build-frontend-offline.sh" --up --wait ||
        fail "Offline frontend deployment failed. Review the npm or Compose output above. $deploy_failure"
else
    printf '%s\n' 'Building and starting the website, API, and SQL Server on Rancher Desktop...'
    "${compose[@]}" up --build --wait --wait-timeout 180 || fail "$deploy_failure"
fi
if $bootstrap; then
    "${compose[@]}" run --rm --no-deps backend --bootstrap --exit ||
        fail 'Administrator bootstrap failed. It refuses to overwrite an existing administrator; do not repeat --bootstrap after successful initialization.'
fi
if $ensure_local_admin; then
    "${compose[@]}" run --rm --no-deps backend --ensure-local-admin --exit ||
        fail 'Local administrator initialization failed. Review the backend command output above; the SQL volume was retained.'
fi
if $seed; then
    "${compose[@]}" run --rm --no-deps backend --seed --exit ||
        fail 'Synthetic seed failed. Seeding requires Development, AUTH_MODE=Local, and DEMO_PASSWORD with 12-128 characters.'
fi
frontend_scheme=$("${compose[@]}" exec -T frontend /nodejs/bin/node -p "process.env.TLS_CERT_FILE ? 'https' : 'http'") ||
    fail 'Could not determine the frontend listener scheme.'
[[ $frontend_scheme == http || $frontend_scheme == https ]] ||
    fail "Unexpected frontend listener scheme: $frontend_scheme"
curl_args=(--silent --show-error --max-time 10 --output /dev/null --write-out '%{http_code}')
if [[ $frontend_scheme == https ]]; then curl_args+=(--cacert "$cert_file"); fi
status=$(curl "${curl_args[@]}" "$frontend_scheme://localhost:8090/health/ready") ||
    fail 'The website cannot reach the API/database.'
[[ $status == 200 ]] || fail "The website cannot reach the API/database (HTTP $status)."
printf '%s\n' 'Ready: https://localhost:8090'
if $seed; then
    printf '%s\n' 'Demo accounts: ana, mihai, ioana, radu; use your configured DEMO_PASSWORD.'
else
    printf '%s\n' 'Sign in with your configured account.'
fi
printf '%s\n' 'Data is retained in the SQL named volume.'
