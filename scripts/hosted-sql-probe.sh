#!/usr/bin/env bash
set -euo pipefail

fail() { printf '%s\n' "$*" >&2; exit 1; }

case "${SQL_PROBE_TARGET:-}:${SQL_SERVER:-}:${SQL_DATABASE:-}" in
  preview:cltteam-building-operations-sql-server:cltteam-building-operations-sql) ;;
  release:cltteam-building-operations-sql-prod-server:cltteam-building-operations-prod) ;;
  *) fail 'SQL_SERVER and SQL_DATABASE must match the selected deployment environment.' ;;
esac
[[ ${SQL_RESOURCE_GROUP:-} == CLTeam_BuildingOperations-rg ]] \
  || fail 'SQL_RESOURCE_GROUP must match the project resource group.'
[[ ${GITHUB_RUN_ID:-} =~ ^[0-9]+$ && ${GITHUB_RUN_ATTEMPT:-} =~ ^[0-9]+$ ]] \
  || fail 'Expected a GitHub Actions run ID and attempt.'

image=mcr.microsoft.com/mssql/server@sha256:11927f5edc5122658e90b3a80ee36e8aef779310bf771415c1d89271859c73fd
scope=(--resource-group "$SQL_RESOURCE_GROUP" --server "$SQL_SERVER" --only-show-errors)
purpose=${SQL_FIREWALL_PURPOSE:-probe}
[[ $purpose == probe || $purpose == migrate ]] || fail 'Invalid SQL firewall rule purpose.'
prefix="gha-${SQL_PROBE_TARGET}-${purpose}"
rule="${prefix}-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}"
managed_rules="[?starts_with(name, '$prefix-') && startIpAddress == endIpAddress && startIpAddress != '0.0.0.0'].name"

remove_rules() {
  local names name
  names=$(az sql server firewall-rule list "${scope[@]}" --query "$managed_rules" --output tsv)
  while IFS= read -r name; do
    [[ $name =~ ^${prefix}-[0-9]+-[0-9]+$ ]] || continue
    if [[ $1 == all || $name == "$rule" ]]; then
      az sql server firewall-rule delete "${scope[@]}" --name "$name" --output none
    fi
  done <<< "$names"
}

case ${1:-} in
  prepare)
    docker pull "$image"
    ;;
  open)
    remove_rules all
    public=$(az sql server show -g "$SQL_RESOURCE_GROUP" -n "$SQL_SERVER" --query publicNetworkAccess --output tsv --only-show-errors)
    [[ $public == Enabled ]] || fail 'SQL public network access is not enabled. No rule was created.'
    entra=$(az sql server ad-only-auth get -g "$SQL_RESOURCE_GROUP" -n "$SQL_SERVER" \
      --query azureAdOnlyAuthentication --output tsv --only-show-errors)
    [[ $entra == true ]] || fail 'SQL must use Entra-only authentication. No rule was created.'
    ip=$(curl --fail --silent --show-error --ipv4 --proto '=https' --max-time 10 --max-filesize 64 https://api.ipify.org)
    python3 -c 'import ipaddress,sys; ip=ipaddress.IPv4Address(sys.argv[1]); sys.exit(0 if ip.is_global and not ip.is_multicast else "Expected a globally routable IPv4 address.")' "$ip"
    az sql server firewall-rule create "${scope[@]}" --name "$rule" \
      --start-ip-address "$ip" --end-ip-address "$ip" --output none
    ;;
  probe)
    [[ $purpose == probe ]] || fail 'Expected the SQL probe firewall purpose.'
    umask 077
    scratch=$(mktemp -d)
    trap 'rm -f -- "$scratch/token" "$scratch/output" "$scratch/passwd"; rmdir -- "$scratch"' EXIT
    uid=$(id -u)
    gid=$(id -g)
    docker run --rm --network none --entrypoint /bin/cat "$image" /etc/passwd > "$scratch/passwd"
    # ODBC resolves the runner UID by name; keep the token readable only by that UID.
    if ! awk -F: -v uid="$uid" '$3 == uid { found = 1 } END { exit !found }' "$scratch/passwd"; then
      printf 'gha-sql-probe:x:%s:%s:SQL connectivity probe:/tmp:/bin/false\n' "$uid" "$gid" >> "$scratch/passwd"
    fi
    az account get-access-token --resource https://database.windows.net/ \
      --query accessToken --output tsv --only-show-errors | tr -d '\r\n' | iconv -f ASCII -t UTF-16LE > "$scratch/token"
    [[ -s $scratch/token ]] || fail 'Azure CLI did not return a SQL access token.'
    sql_script="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/hosted-sql-probe.sql"
    # Azure SQL firewall changes can take five minutes to propagate.
    for ((attempt = 0; attempt <= 10; attempt++)); do
      if ((attempt > 0)); then sleep 30; fi
      if docker run --rm --network host --user "$uid:$gid" \
        --mount "type=bind,src=$scratch/passwd,dst=/etc/passwd,readonly" \
        --mount "type=bind,src=$scratch/token,dst=/sql-token,readonly" \
        --mount "type=bind,src=$sql_script,dst=/probe.sql,readonly" \
        --entrypoint /opt/mssql-tools18/bin/sqlcmd "$image" \
        -S "tcp:$SQL_SERVER.database.windows.net,1433" -d "$SQL_DATABASE" \
        -G -P /sql-token -N -b -l 15 -t 30 -i /probe.sql > "$scratch/output" 2>&1; then
        cat "$scratch/output"
        exit 0
      fi
      if ! grep -qiE '40615|Client with IP address .* is not allowed' "$scratch/output"; then
        cat "$scratch/output" >&2
        fail 'Hosted SQL probe failed. Check Entra database access and client configuration.'
      fi
    done
    fail 'Azure SQL did not admit this runner before the retry limit. No broader IP rule was added.'
    ;;
  migrate)
    [[ $purpose == migrate ]] || fail 'Expected the SQL migration firewall purpose.'
    [[ ${BACKEND_IMAGE:-} =~ ^clteambuildgoperationscontainerregistry\.azurecr\.io/building-operations-backend@sha256:[a-f0-9]{64}$ ]] \
      || fail 'Expected a verified backend image digest.'
    case "$SQL_PROBE_TARGET:${GITHUB_REF:-}" in
      preview:refs/heads/preview) ;;
      release:refs/tags/v*)
        [[ $GITHUB_REF =~ ^refs/tags/v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]] || fail 'Invalid release tag.' ;;
      *) fail 'Triggering ref does not match the SQL target.' ;;
    esac
    refs=$(git ls-remote --exit-code origin "$GITHUB_REF" "$GITHUB_REF^{}")
    current=$(awk -v ref="$GITHUB_REF" '$2 == ref { oid=$1 } $2 == ref "^{}" { peeled=$1 } END { print (peeled ? peeled : oid) }' <<<"$refs")
    [[ $current == "$(git rev-parse HEAD)" ]] || fail 'The triggering ref moved; no schema writes made.'
    mode=check
    [[ ${APPLY_HOSTED_MIGRATIONS:-} != true ]] || mode=apply
    umask 077
    token=$(mktemp)
    trap 'rm -f -- "$token"' EXIT
    az account get-access-token --resource https://database.windows.net/ \
      --query accessToken --output tsv --only-show-errors | tr -d '\r\n' > "$token"
    [[ -s $token ]] || fail 'Azure CLI did not return a SQL access token.'
    docker run --rm --pull never --network host --user "$(id -u):$(id -g)" \
      --mount "type=bind,src=$token,dst=/run/sql-token,readonly" \
      "$BACKEND_IMAGE" --migrate-hosted "$SQL_PROBE_TARGET" "$mode"
    ;;
  cleanup)
    remove_rules current
    ;;
  *)
    fail 'Usage: hosted-sql-probe.sh {prepare|open|probe|migrate|cleanup}'
    ;;
esac
