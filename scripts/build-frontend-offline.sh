#!/usr/bin/env bash
set -euo pipefail

case "${1-}:${2-}:$#" in
    ::0) compose_args=(build frontend) ;;
    --up::1) compose_args=(up --build) ;;
    --up:--wait:2) compose_args=(up --build --wait --wait-timeout 180) ;;
    *) printf 'Usage: %s [--up [--wait]]\n' "$0" >&2; exit 2 ;;
esac

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$root"
compose_options=()
if [[ ${2-} == --wait && -f .env ]]; then
    compose_options=(--env-file "$root/.env")
fi

platform=${DOCKER_DEFAULT_PLATFORM:-$(docker info --format 'linux/{{.Architecture}}')}
case "$platform" in
    linux/amd64|linux/x86_64) cpu=x64 ;;
    linux/arm64|linux/arm64/v8|linux/aarch64) cpu=arm64 ;;
    *) printf 'Unsupported Docker platform for the frontend cache: %s\n' "$platform" >&2; exit 1 ;;
esac

registry=${NPM_REGISTRY:-}
if [[ -z $registry ]]; then
    npm_configuration=$(npm config list)
    registry=$(printf '%s\n' "$npm_configuration" | sed -n 's/^registry = "\(.*\)"$/\1/p' | tail -n 1)
    if [[ -z $registry ]] && { [[ -n ${HTTPS_PROXY:-}${HTTP_PROXY:-}${https_proxy:-}${http_proxy:-} ]] ||
        grep -Eq '^(https-proxy|proxy) = "' <<<"$npm_configuration"; }; then
        registry=$(npm config get registry)
    fi
    registry=${registry:-https://packagefeedproxy.microsoft.io/npm/}
fi
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT

cp frontend/package.json frontend/package-lock.json "$scratch/"
(
    cd "$scratch"
    npm exec --yes --registry="$registry" --package=npm@11.19.1 -- \
        npm ci --registry="$registry" --cache="$scratch/npm-cache" \
        --os=linux --cpu="$cpu" --libc=glibc --ignore-scripts --no-audit --no-fund
)

# Only send the package data, not npm configuration, metadata indexes, or logs.
mkdir "$scratch/dependencies"
mv "$scratch/npm-cache/_cacache/content-v2" "$scratch/dependencies/"
(
    export FRONTEND_NPM_CACHE_DIR="$scratch/dependencies" NPM_REGISTRY="$registry"
    # The second Compose file changes only the frontend build.
    docker compose "${compose_options[@]}" -f docker-compose.yaml -f docker-compose.frontend-offline.yaml "${compose_args[@]}"
)
