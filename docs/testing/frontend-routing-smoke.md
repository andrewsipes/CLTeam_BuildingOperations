# FE-C03 local routing smoke test

Use the feature branch with Rancher Desktop in dockerd mode. Follow the
[HTTPS and environment setup](../../README.md#start-locally) and use only
synthetic data. Use a distinct Compose project; it still binds ports 8090
and 8080, so stop any conflicting stack without deleting volumes.

From the worktree root in WSL or Linux, initialize HTTPS for this worktree,
then start the source build:

```bash
pwsh -NoProfile -File scripts/Initialize-LocalHttps.ps1
bash scripts/deploy-rancher.sh --project-name fe-c03-smoke --ensure-local-admin --seed
```

The HTTPS pair in `artifacts/https` is untracked and does not carry over to
new worktrees. If the Windows browser does not trust this certificate, open
PowerShell in the same worktree and run `.\scripts\Initialize-LocalHttps.ps1 -Trust`.
If Rancher still reports `/certs/localhost.pem` missing after initialization,
recreate only the `backend` and `frontend` services for the same Compose
project:

```bash
docker compose --project-name fe-c03-smoke up -d --no-build --no-deps --force-recreate backend frontend
```

This refreshes their certificate mounts without touching the SQL volume.

Add `--offline-frontend` if the Docker build cannot reach npm. In local
Development mode, add the [four role fixtures](../../README.md#optional-local-role-test-accounts)
using the same project name. Bash equivalent of the role-test setup:

```bash
read -rs -p 'Synthetic role-test password (8-128 characters): ' role_password
printf '\n'
RoleTests__Password="$role_password" docker compose --project-name fe-c03-smoke \
  run --rm --no-deps -e RoleTests__Password backend --seed-role-tests --exit
unset role_password
```

Open `https://localhost:8090`. Use separate browser sessions or sign out
between accounts. Check both direct visits and sidebar navigation.

| Account | Allowed example | Restricted example |
|---|---|---|
| `testadministrator` | `/administration`: people and access | In a repair, do not show technician execution or resident confirmation actions unless separately granted. |
| `testbuildingmanager` | `/properties`: inventory in Role Test Building | `/administration`: show 403 and hide its navigation item. |
| `testresident` | `/map`: read-only scoped floor map, and `/residents`: associated lease | `/audit`: show 403 without loading audit records. |
| `testtechnician` | `/work-orders`: open an assigned repair and see permitted actions | `/billing`: show 403 without loading statements. |

- Visit `/notifications` and a valid repair URL while signed out. Sign in
  and verify the same destination returns. If Entra is configured, repeat
  with a permitted tenant account; the synthetic provider test is not a
  substitute for testing that tenant.
- Change the selected building, open a linked screen and verify the
  selection carries over. Check that the unread notification badge remains
  visible, and that inbox actions and repair links still work.
- From `/dashboard`, follow a role-specific widget link: access management
  for administrators, leases for managers, an assigned repair for
  technicians, or unit and household for residents. Verify the destination
  opens without a hash and preserves the selected building.
- Check `/#map`, `/#work-orders/<id>` and `/work-orders#work-orders/<id>`
  with a known fixture ID. Compare a restricted repair with a missing one:
  show the API's 403 or 404 as returned, without exposing extra record data.
- Visit an unknown path and an invalid repair ID. Expect the not-found view.
  To check the 500 experience without deploying a fault, use the frontend
  error-page test (`npm test -- src/app/error.test.tsx` from `frontend`);
  it verifies that the retry button invokes the boundary reset.
  An unavailable API must not be presented as a missing record.
