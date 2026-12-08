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

## M7-04 dashboard acceptance

Visit `/dashboard` with each synthetic account above, using desktop and
mobile widths (1440px and 390px). Select an assigned building for the
building-scoped roles. Check the modules against this matrix:

| Role | Required information |
|---|---|
| Building manager | Selected-building residential occupancy percentage, leased/vacant counts; open work by every status and priority (including zero counts); unresolved SLA breaches and request ageing; outstanding balances; cumulative 30/60/90-day lease expirations; missing readings for the labelled current UTC calendar month. |
| Technician | Only personal assigned unfinished work, due-today and overdue totals; combined queue filters, pagination, locations, and permitted lifecycle actions. |
| Resident | Own current unit, own open requests, latest issued statement and actual balance, latest visible announcements. |
| Administrator | Platform-wide distinct enabled users by role and building overview, measured instance-local background-job health, recent platform-wide audit actions with actor and time. |

- Cards should stack without fixed-height row gaps, retain readable labels
  and values, and fit the viewport. Narrow work tables scroll inside their
  focusable container; headings and action buttons must not wrap one letter
  at a time. Verify keyboard scrolling and visible focus.
- Failed or stale job health must not use the healthy green badge.
  Keep the status text and instance-local/freshness explanation visible.
- In the technician queue, **Due today** and **Overdue** start selected together.
  Toggle these count buttons independently; **Open** selects the entire open
  queue instead, including future deadlines. Search, status, and priority still
  combine with the selected deadline filters; counts remain whole-queue totals.
  Overdue rows are red and labelled Overdue; work due today but not yet overdue
  is yellow and labelled Due today. Already overdue today takes red precedence
  and matches either filter without duplicate rows. Check keyboard operation,
  page reset after filtering, and the empty state when all filters are off.
- Verify zero residential units displays "Not applicable", not `NaN`,
  infinity, or a misleading occupancy percentage. Empty queues, maps,
  configuration, and announcements must say what is missing.
- Make a role summary temporarily unavailable in an isolated synthetic
  harness: retain a named loading/error module with refresh guidance, never
  substitute healthy zeros, and keep independently available modules usable.
- Change buildings and refresh; old personal/financial/queue data must
  disappear while loading. Accounts with multiple roles share one module
  pool without widening personal resident/technician projections.
- Check direct API role/building denial and revocation separately using
  SQL-backed integration tests. Browser checks with intercepted synthetic
  responses establish layout/client request isolation, not backend authorization
  or a real-tenant sign-in. Never seed the existing deployment just for screenshots.

### Personal module layouts

- Verify there is exactly one **Customize layout** control and one module
  pool, including **My notifications** and **My profile & access**.
  Choose **Customize layout**. Set module width to
  Small, Medium, or Full row, and height to Fit content, Short, or Tall.
  Short/Tall modules retain all content in a keyboard-focusable scrolling area.
- In **Choose modules**, select modules by name to show or hide them.
  All required modules start enabled. The picker lists only widgets for the
  account's authorized roles in the selected building, plus shared widgets.
  Hiding one or injecting a staff widget name into saved preferences must
  never enable another role's widget or fetch its data. Additive roles must
  not produce duplicate metering, announcement, or audit widgets.
- Drag a named module's **Drag to move** handle onto another module to place
  it immediately before that module. The drop target has a dashed outline.
  There is no numeric Position selector. **Move earlier/later** buttons
  provide keyboard and touch placement and skip hidden modules. Verify DOM,
  reading, and keyboard order follow the visible order. Shared widgets can
  move freely before, after, and between authorized role widgets.
- Changing layout must not change displayed counts, request scope, queue
  permissions, or CSV authorization. CSV export remains explicitly scoped
  to the selected building, even on the platform dashboard.
- Reload and confirm module selection, order, and sizes persist. Re-enable
  a hidden module and confirm it retains its previous size and order.
  Sign in to the same account in another browser/device and confirm the same
  saved layout loads. Switch buildings: preferences follow the account while
  data and available widgets remain building/role scoped. Editing in a building
  without a particular role must retain preferences for its unavailable widgets.
  Switch accounts and confirm layout isolation. Administrator data remains
  platform-wide when the building selector changes.
- Choose **Reset layout**, reload, and confirm all default modules, order,
  and sizes return. If all modules are unchecked, show a clear empty state
  with access to the picker and Reset.
  At 390px all widths stack in one column without losing content.
- Make account-layout GET fail: keep dashboard data usable but disable layout
  edits and reset until **Reload saved layout** succeeds. Never overwrite an
  unknown saved layout with defaults.
- Make PUT fail: retain the visible draft and show that changes are not saved.
  **Retry saving layout** must retry the draft. Edit from two authenticated
  sessions: the stale save must return 409 without overwriting the newer layout.
  **Reload saved layout** explicitly discards the draft and loads account state.
  Invalid stored layouts must show an error, not a false saved confirmation.
