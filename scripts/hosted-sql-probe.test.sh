#!/usr/bin/env bash
set -euo pipefail

probe="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/hosted-sql-probe.sh"
scratch=$(mktemp -d)
trap 'rm -f -- "$scratch/az" "$scratch/curl" "$scratch/docker" "$scratch/calls"; rmdir -- "$scratch"' EXIT

cat > "$scratch/az" <<'STUB'
#!/usr/bin/env bash
case "$*" in
  'sql server show '*) printf '%s\n' "$PUBLIC";;
  'sql server ad-only-auth get '*) printf '%s\n' "$ENTRA";;
  'sql server firewall-rule list '*)
    printf '%s\n' gha-preview-probe-55-1 gha-preview-probe-90-2 gha-release-probe-55-1 gha-release-probe-90-2 admin-rule gha-preview-probe-not-ours
    ;;
  'sql server firewall-rule create '*|'sql server firewall-rule delete '*)
    printf '%s\n' "$*" >> "$CALLS"
    ;;
  'account get-access-token '*) printf '%s\n' mock-token;;
  *) exit 99;;
esac
STUB
cat > "$scratch/curl" <<'STUB'
#!/usr/bin/env bash
printf '%s' "$EGRESS"
STUB
cat > "$scratch/docker" <<'STUB'
#!/usr/bin/env bash
set -eu
[[ $* == *' -G -P /sql-token -N -b '* && $* != *' -C '* ]]
for arg in "$@"; do
  if [[ $arg == type=bind,src=*,dst=/sql-token,readonly ]]; then
    token=${arg#type=bind,src=}
    token=${token%,dst=/sql-token,readonly}
    [[ $(iconv -f UTF-16LE -t ASCII "$token") == mock-token ]]
    printf '%s\n' "$token" >> "$CALLS"
    echo 'Mock encrypted connection passed.'
    exit 0
  fi
done
exit 99
STUB
chmod +x "$scratch/az" "$scratch/curl" "$scratch/docker"

export PATH="$scratch:$PATH" CALLS="$scratch/calls"
export SQL_PROBE_TARGET=preview SQL_RESOURCE_GROUP=CLTeam_BuildingOperations-rg
export SQL_SERVER=cltteam-building-operations-sql-server SQL_DATABASE=cltteam-building-operations-sql
export GITHUB_RUN_ID=90 GITHUB_RUN_ATTEMPT=2 PUBLIC=Enabled ENTRA=true EGRESS=8.8.8.8

bash "$probe" open
grep -q -- '--name gha-preview-probe-90-2 --start-ip-address 8.8.8.8 --end-ip-address 8.8.8.8' "$CALLS"
grep -q -- '--name gha-preview-probe-55-1' "$CALLS"
test "$(wc -l < "$CALLS")" -eq 3

: > "$CALLS"
if EGRESS=10.0.0.1 bash "$probe" open; then
  echo 'A private IPv4 must not produce a rule.' >&2
  exit 1
fi
if PUBLIC=Disabled bash "$probe" open || ENTRA=false bash "$probe" open; then
  echo 'An ineligible SQL server must not get a rule.' >&2
  exit 1
fi
if SQL_PROBE_TARGET=release bash "$probe" open || SQL_DATABASE=cltteam-building-operations-prod bash "$probe" open; then
  echo 'A mismatched server or database must not produce a rule.' >&2
  exit 1
fi
test ! -s "$CALLS"

bash "$probe" cleanup
grep -q -- '--name gha-preview-probe-90-2' "$CALLS"
test "$(wc -l < "$CALLS")" -eq 1

: > "$CALLS"
export SQL_PROBE_TARGET=release SQL_SERVER=cltteam-building-operations-sql-prod-server SQL_DATABASE=cltteam-building-operations-prod
bash "$probe" open
grep -q -- '--name gha-release-probe-90-2 --start-ip-address 8.8.8.8 --end-ip-address 8.8.8.8' "$CALLS"
grep -q -- '--name gha-release-probe-55-1' "$CALLS"
test "$(wc -l < "$CALLS")" -eq 3
if grep -q 'gha-preview-probe' "$CALLS"; then
  echo 'A Production run must not change Preview rules.' >&2
  exit 1
fi

: > "$CALLS"
bash "$probe" probe
token_path=$(cat "$CALLS")
test -n "$token_path"
test ! -e "$token_path"
echo 'Hosted SQL environment guards, firewall scope and token lifecycle tests passed.'
