#!/usr/bin/env bash
set -euo pipefail

probe="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/hosted-sql-probe.sh"
scratch=$(mktemp -d)
trap 'rm -f -- "$scratch/az" "$scratch/curl" "$scratch/docker" "$scratch/git" "$scratch/sleep" "$scratch/calls" "$scratch/delays" "$scratch/attempts"; rmdir -- "$scratch"' EXIT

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
[[ ${CURL_FAIL:-0} == 0 ]] || exit 22
printf '%s' "$EGRESS"
STUB
cat > "$scratch/sleep" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$1" >> "$DELAYS"
STUB
cat > "$scratch/docker" <<'STUB'
#!/usr/bin/env bash
set -eu
if [[ $* == *' --network none --entrypoint /bin/cat '* ]]; then
  echo 'mssql:x:10001:0:SQL Server:/home/mssql:/bin/bash'
  exit 0
fi
[[ $* == *' -G -P /sql-token -N -b '* && $* != *' -C '* ]]
token= passwd=
for arg in "$@"; do
  case "$arg" in
    type=bind,src=*,dst=/sql-token,readonly)
      token=${arg#type=bind,src=}; token=${token%,dst=/sql-token,readonly};;
    type=bind,src=*,dst=/etc/passwd,readonly)
      passwd=${arg#type=bind,src=}; passwd=${passwd%,dst=/etc/passwd,readonly};;
  esac
done
[[ -n $token && -n $passwd && $* == *" --user $(id -u):$(id -g) "* ]]
[[ $(stat -c '%a' "$token") == 600 && $(iconv -f UTF-16LE -t ASCII "$token") == mock-token ]]
awk -F: -v uid="$(id -u)" '$1 != "" && $3 == uid { found = 1 } END { exit !found }' "$passwd"
printf 'attempt\n' >> "$ATTEMPTS"
if [[ ${NON_FIREWALL_FAILURE:-0} == 1 ]]; then echo 'Mock client configuration failure.'; exit 1; fi
if (( $(wc -l < "$ATTEMPTS") <= ${FIREWALL_DENIALS:-0} )); then echo 'Mock firewall error 40615.'; exit 1; fi
printf '%s\n' "$token" >> "$CALLS"
echo 'Mock encrypted connection passed.'
STUB
chmod +x "$scratch/az" "$scratch/curl" "$scratch/docker" "$scratch/sleep"

export PATH="$scratch:$PATH" CALLS="$scratch/calls" DELAYS="$scratch/delays" ATTEMPTS="$scratch/attempts"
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
if CURL_FAIL=1 bash "$probe" open; then
  echo 'Failed IPv4 discovery must not produce a rule.' >&2
  exit 1
fi
test "$(wc -l < "$CALLS")" -eq 8
test "$(grep -c '^sql server firewall-rule delete .*--name gha-preview-probe-55-1 ' "$CALLS")" -eq 4
if grep -q '^sql server firewall-rule create ' "$CALLS"; then exit 1; fi
: > "$CALLS"
if SQL_PROBE_TARGET=other bash "$probe" open ||
  SQL_PROBE_TARGET=release SQL_SERVER=cltteam-building-operations-sql-prod-server bash "$probe" open ||
  SQL_DATABASE=cltteam-building-operations-prod bash "$probe" open; then
  echo 'A mismatched server or database must not produce a rule.' >&2
  exit 1
fi
test ! -s "$CALLS"

bash "$probe" cleanup
grep -q -- '--name gha-preview-probe-90-2' "$CALLS"
test "$(wc -l < "$CALLS")" -eq 1

: > "$CALLS"
export SQL_PROBE_TARGET=release
bash "$probe" open
grep -q -- ' --server cltteam-building-operations-sql-server ' "$CALLS"
grep -q -- '--name gha-release-probe-90-2 --start-ip-address 8.8.8.8 --end-ip-address 8.8.8.8' "$CALLS"
grep -q -- '--name gha-release-probe-55-1' "$CALLS"
test "$(wc -l < "$CALLS")" -eq 3
if grep -q 'gha-preview-probe' "$CALLS"; then
  echo 'A Production run must not change Preview rules.' >&2
  exit 1
fi

: > "$CALLS"
: > "$ATTEMPTS"
FIREWALL_DENIALS=10 bash "$probe" probe
test "$(wc -l < "$ATTEMPTS")" -eq 11
test "$(awk '{ sum += $1 } END {print sum}' "$DELAYS")" -eq 300
token_path=$(cat "$CALLS")
test -n "$token_path"
test ! -e "$token_path"
test ! -e "$(dirname -- "$token_path")/passwd"
: > "$ATTEMPTS"; : > "$DELAYS"
if NON_FIREWALL_FAILURE=1 bash "$probe" probe; then exit 1; fi
test "$(wc -l < "$ATTEMPTS")" -eq 1
test ! -s "$DELAYS"

: > "$CALLS"
export SQL_FIREWALL_PURPOSE=migrate
bash "$probe" open
grep -q -- '--name gha-release-migrate-90-2 --start-ip-address 8.8.8.8 --end-ip-address 8.8.8.8' "$CALLS"
if grep -q 'gha-release-probe-' "$CALLS"; then exit 1; fi
export BACKEND_IMAGE="clteambuildgoperationscontainerregistry.azurecr.io/building-operations-backend@sha256:$(printf 'a%.0s' {1..64})"
export GITHUB_REF=refs/tags/v0.3.0
cat > "$scratch/git" <<'STUB'
#!/usr/bin/env bash
case "$1" in
  ls-remote)
    if [[ $GITHUB_REF == refs/heads/preview ]]; then
      printf '%s\t%s\n' "${REMOTE_HEAD:-sourceHead}" "$GITHUB_REF"
    else
      printf 'tagObject\t%s\n%s\t%s^{}\n' "$GITHUB_REF" "${REMOTE_HEAD:-sourceHead}" "$GITHUB_REF"
    fi ;;
  rev-parse) echo sourceHead;;
  *) exit 99;;
esac
STUB
chmod +x "$scratch/git"
cat > "$scratch/docker" <<'STUB'
#!/usr/bin/env bash
set -eu
[[ $* == *' --pull never '* && $* == *' --user '"$(id -u):$(id -g)"* ]]
token=
for arg in "$@"; do
  case "$arg" in
    type=bind,src=*,dst=/run/sql-token,readonly)
      token=${arg#type=bind,src=}; token=${token%,dst=/run/sql-token,readonly};;
  esac
done
[[ -n $token && $(stat -c '%a' "$token") == 600 && $(cat "$token") == mock-token ]]
printf '%s\n' "$token" "${*: -3}" >> "$CALLS"
STUB
: > "$CALLS"
if REMOTE_HEAD=moved bash "$probe" migrate; then exit 1; fi
test ! -s "$CALLS"
bash "$probe" migrate
APPLY_HOSTED_MIGRATIONS=true bash "$probe" migrate
grep -Fxq -- '--migrate-hosted release check' "$CALLS"
grep -Fxq -- '--migrate-hosted release apply' "$CALLS"
while IFS= read -r token_path; do test ! -e "$token_path"; done < <(grep -v '^--' "$CALLS")
if BACKEND_IMAGE="${BACKEND_IMAGE%@*}:latest" bash "$probe" migrate; then exit 1; fi
: > "$CALLS"
if GITHUB_REF=refs/heads/preview bash "$probe" migrate; then exit 1; fi
if GITHUB_REF=refs/tags/v01.3.0 bash "$probe" migrate; then exit 1; fi
test ! -s "$CALLS"

export SQL_PROBE_TARGET=preview SQL_SERVER=cltteam-building-operations-sql-server SQL_DATABASE=cltteam-building-operations-sql
if GITHUB_REF=refs/tags/v0.3.0 bash "$probe" migrate; then exit 1; fi
if GITHUB_REF=refs/heads/main bash "$probe" migrate; then exit 1; fi
test ! -s "$CALLS"
GITHUB_REF=refs/heads/preview APPLY_HOSTED_MIGRATIONS=true bash "$probe" migrate
grep -Fxq -- '--migrate-hosted preview apply' "$CALLS"
while IFS= read -r token_path; do test ! -e "$token_path"; done < <(grep -v '^--' "$CALLS")
echo 'Hosted SQL environment guards, firewall scope and token lifecycle tests passed.'
