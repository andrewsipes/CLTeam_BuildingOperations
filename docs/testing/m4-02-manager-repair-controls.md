# M4-02 manager repair controls - 2026-12-15

## Scope and baseline

This verifies the dated manager-override amendment in
[M4 maintenance lifecycle](../specs/m4-maintenance-lifecycle.md), not completion
of every M4 backlog item.

Branch: `m2-02-derived-unit-status`. Preview `75d52ea218eba3daecbafdf7714aaafda2a7b288`
was fast-forwarded into the branch without a new commit. Existing M2-02 changes
were preserved. No commit, push or pull request had been created at that
validation checkpoint; publication was subsequently authorized by the engineer.

The backend owns authorization and state validation. An exact BuildingManager
role for the repair's building permits every distinct status transition,
including reopening Closed or Cancelled work and changing an expired Resolved
item. An administrator or a manager in another building does not acquire that
override. Assigned still requires an enabled technician in the same building.
Existing resident and assigned-technician lifecycle rules remain.

The main Maintenance page remains a search/filter/sort list with links to
individual repairs. Repair details start with a management panel containing
status, priority, eligible assignment and refresh. Comments, attachments, notes,
history and repair details remain available below it.

## Automated evidence

Toolchains: cached .NET SDK 10.0.405 and Node 24.22.3 / npm 11.19.1. SQL tests use
the repository's disposable SQL harness, not the engineer's application data.
No new package was installed.

| Check | Result |
| --- | --- |
| Selected SQL-backed lifecycle, permissions, availability, migration and API-contract tests | PASS: 57/57 |
| Manager transition matrix within that selection | PASS: all 56 distinct source/target pairs |
| UI regressions: workflows, permissions, dashboard, properties, workspace-cache, App and ownership | PASS: 178/178 |
| `npm run lint` | PASS, no warnings |
| `npm run format:check` | PASS |
| `npm run typecheck` | PASS |
| `npm run api:check` | PASS after regenerating Git-normalized client line endings |
| `npm run test:server` | PASS: 8/8 |
| `npm run build` | PASS |
| `node --test scripts\api-conventions.test.mjs` | PASS: 39/39 |
| `node scripts\check-api-conventions.mjs --base origin/preview --report artifacts\api-conventions.md` | PASS against `75d52ea`; 115 operations, 44 pre-existing success-metadata gaps |
| `.\scripts\Test-MigrationPolicy.ps1` | PASS: 17 policy-counted versioned migrations |
| `bash scripts/hosted-sql-probe.test.sh` | PASS using the cached SQL image with networking disabled and mocked Azure/Docker calls |
| `git diff --check` | PASS |

SQL result:
`artifacts\tests\_703ad3c94964_2026-12-15_21_22_20_net10.0.trx`.
The 18 runtime migrations include the pre-existing legacy migration excluded
from the policy count. The repair-control amendment adds no migration.

The SQL selection was:

```powershell
$filter = @(
  'FullyQualifiedName~BuildingManagerCanOverride'
  'FullyQualifiedName~ManagerOverridesReject'
  'FullyQualifiedName~ManagerRoleInAnotherBuilding'
  'FullyQualifiedName~OnlyTheScopedBuildingManager'
  'FullyQualifiedName~StaffCanReject'
  'FullyQualifiedName~MaintenanceLifecycle'
  'FullyQualifiedName~AssigningTechnician'
  'FullyQualifiedName~Reassignment'
  'FullyQualifiedName~InvalidAndUnauthorizedAssignment'
  'FullyQualifiedName~ExpiredReopening'
  'FullyQualifiedName~AutoClosePreserves'
  'FullyQualifiedName~TechnicianMapsAndExecution'
  'FullyQualifiedName~UnitStatus'
  'FullyQualifiedName~UnitAvailability'
  'FullyQualifiedName~ApiContractTests'
) -join '|'
.\scripts\Test-Backend.ps1 -KeepResults -Filter $filter
```

The UI regression command, run from `frontend`, was:

```text
npm test -- src/workflows.test.tsx src/permissions.test.tsx src/dashboard.test.tsx src/properties.test.tsx src/workspace-cache.test.ts src/App.test.tsx src/ownership.test.tsx
```

### Edge cases covered

- Every successful transition changes the version and atomically records
  status history, semantic before/after audit and a reporter notification.
  Complementary database-trigger audit records remain enabled.
- Same-status writes, stale versions, missing/null/unknown enum values and
  absent or incorrectly sized versions fail without adding history or outbox
  messages.
- A missing, disabled or wrong-building assignee cannot enter Assigned.
- Closed and Cancelled can reopen. Entering Resolved starts a new resolution
  window; leaving it clears the automatic-close deadline. Closed preserves a
  genuine resolution timestamp, while returning to active work clears it.
- Only the exact scoped manager can edit terminal priority. Editing Resolved
  priority recalculates its deadline from the original resolution instant,
  never from the edit time.
- Another-building manager role does not elevate an administrator, technician
  or resident in the repair's building. An unrelated caller cannot read it.
- Concurrent UI saves and refresh are blocked while a management action is
  pending. A conflict retains the selection and reports failure, not success.
  Refresh obtains the current values and version before the next write.
- Priority does not change repair status. Search/status filters remain in the
  list URL, and selection opens the dedicated repair route.

### Real-browser verification

The integrated suite uses native Microsoft Edge against a unique disposable
localhost deployment with synthetic credentials and fixtures. It selects
`repair-management.spec.ts`, `unit-status.spec.ts` and
`signature-scenarios.spec.ts`, with one worker and no retries. Background jobs
are enabled for the existing notification scenarios.

| Independent Edge scenario | Result |
| --- | --- |
| Manager repair controls, conflicts and role boundaries | PASS: 18.8 s |
| M2-02 availability, stale writes and privacy | PASS: 15.6 s |
| Preview Scenario A: responsive repair lifecycle and notifications | PASS: 28.2 s |
| Preview Scenario B: statements and simulated payment | PASS: 19.4 s |
| Preview M3: competing lease-draft activation | PASS: 9.8 s |

The manager scenario exercises hold/resolution, terminal-priority edits,
two-session conflict/refresh, reopening and the derived map state. It checks
that administrator and resident pages do not gain the manager override.
The existing signature scenarios exercise responsive resident/technician,
manager and administrator flows as well as lease-draft activation.

An initial run exposed an exact-label selector mismatch and shared
per-minute limits across independent scenarios. The priority selector now uses
its accessible combobox role. Each final scenario starts with a fresh disposable
backend process so it does not inherit another scenario's counters; application
rate limits are unchanged. The two new scenarios and three Preview scenarios
were verified in separate invocations against the same production build.
Screenshots are written to ignored `artifacts\m202-browser`, not over the
baseline documentation images. The manager screenshot was visually reviewed:
`artifacts\m202-browser\repair-management.spec.ts-\repair-management-manager--901df-st-detail-roles-stay-scoped\manager-repair-controls.png`.
The same synthetic screenshot is retained for PR review at
[manager repair controls](evidence/m2-02/manager-repair-controls.png).

## Local deployment and data preservation

The normal local stack was rebuilt and redeployed successfully:

```powershell
$env:DEMO_REFERENCE_DATE = '2026-12-13'
.\scripts\Deploy-Rancher.ps1 -RequireLocalSecrets
```

Verification completed on 2026-12-15 at 21:48 UTC. The frontend, backend and SQL
containers are healthy, and `http://localhost:8090/health/ready` returns 200.
The deployment reused the encrypted local credentials, the existing
`clteam-building-operations_operations-sql` volume at `/var/opt/mssql`, and the
existing `clteam-building-operations_operations-keys` volume at `/keys`.
No bootstrap, reseeding, password reset or Azure deployment was performed.

Native Edge against this normal deployment confirmed the existing manager's
repair detail exposes all eight status options, Update status, Change priority
and Refresh repair. Selecting the existing unit also exposes its private
availability editor. The existing administrator does not receive the manager
status selector. The resident map redacts occupancy, and the private
availability endpoint returns 403 for that resident.

An initial direct-CDP smoke timed out driving the availability editor with a
manually dispatched DOM event. Real-browser selection verified the same
deployed editor successfully, without an application change. These normal-stack
checks read domain records only; mutation scenarios ran on disposable data.

Before/after ordered-row SHA-256 snapshots match for all four domain tables:
68 units, 124 contacts, 300 repairs and 60 leases. The runtime migration count
remains 18. Ignored snapshot files are
`artifacts\m202-repair-controls-before.json` and
`artifacts\m202-repair-controls-after.json`.

## Engineer validation in the application

1. Sign in at `http://localhost:8090` as the existing `mihai` manager account,
   using the existing password. Select the affected building.
2. Open Maintenance. Use Find a repair to search and filter the list, then open
   the repair. Confirm Repair management is above the status/history content.
3. Choose a different Repair status, then Update status. Confirm the status
   badge and history change. Closed and rejected repairs can also return to
   active work.
4. To enter Assigned, first move to Triaged if necessary, select an eligible
   building technician and use Assign technician. The status override is not
   an instruction to invent an assignee.
5. Select a different priority and use Change priority. Confirm the priority
   changes without changing the status. Use Refresh repair to read current
   values after another person makes a change.
6. To test a conflict, open the same repair in two separate signed-in browser
   contexts. Save in one, then save an old selection in the other. The second
   must report a conflict and retain the selection; refresh before retrying.
7. Check the unit map. InProgress means Under maintenance; Submitted, Triaged,
   Assigned and OnHold mean Open issue. Resolved, Closed and Cancelled are
   inactive. Another active repair for the same unit can keep Open issue
   visible; the manual Unavailable marker has higher precedence.

Use synthetic/test repairs for write validation. The deployment smoke check
only reads existing repairs and controls; it does not change their state.
The issue remains open and in progress for engineer review.
