# M7-03 audit viewer: verification and acceptance

Verified locally on 2026-12-08 on `m7-03-audit-viewer`, based on preview
`78fe897fb14838493a2ddbc52851a1696c0a017c`. Main was checked at
`aab77de6d2835ee912275f60838b47f1be38e484`. The
[spec](../specs/m7-03-audit-viewer.md) was committed before implementation in
`f1ddc44`. Work item: [M7-03 (#69)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/69).

## Requirement evidence

| Requirement | Implementation and reason | Verified evidence |
|---|---|---|
| Entity filter | Exact entity type and optional primary entity GUID narrow the audit story to the relevant object. | SQL tests exercise each separately and in combination; deployed browser combines entity with actor/action/date. |
| Actor filter | Account GUID, current display-name fragment or actor kind supports people, System and Anonymous records. | SQL tests cover names, IDs and kinds; deployed browser filters actual System records. |
| Action filter | Literal substring of the stored semantic action finds event families without inventing a fixed list. | Combined SQL test and deployed browser filter action with the other criteria. |
| Date range | API uses inclusive `from` and exclusive `until`; the UI's Through date includes the whole UTC calendar day. | SQL checks midnight, the final tick of a day and explicit positive UTC offsets; component/browser checks verify next-day conversion. |
| Server-side pagination | Authorized, filtered EF query is ordered before `PageAsync` executes SQL Skip/Take and count. Page sizes are bounded to 1-100; UI offers 25/50/100. | SQL tests prove 2+1 pages, filtered total 3, deterministic timestamp ties, newest/oldest order and empty beyond-end page retaining total. Browser fetched a real second page. |
| Search and sorting | Metadata-only search and timestamp/ID ordering run on the server, not a downloaded log. | SQL checks literal `%`, correlation ID, actor search and exclusion of private change text. Browser verifies oldest-first results and empty metadata search. |
| M7-02 access/integrity | Existing administrator/global and manager/explicit-building authorization runs before query filters. No audit mutation route or schema change. | SQL checks administrator global results, manager's building, inaccessible-building counts, 403 for global/other-building/resident/technician and 401 anonymously. Existing raw-SQL immutability tests pass. |
| M7-01 record details | Reuses the existing audit response and safely rendered UTC/actor/entity/outcome/change-set/correlation columns. Administrator scope includes unscoped sign-ins and rejected attempts. | Original details/markup-safety component test and complete M7-01 capture/rollback/correction regression suite pass. Browser screenshot includes expanded structured changes. |
| Usable query state | Draft filters apply together; Apply/Clear, scope and page-size changes reset to page one. Loading, no-match, invalid-range and request-error states remain explicit. | Six viewer component tests; live browser verifies combined filters, reset and no-match state. |

Primary implementation:
[controller](../../backend/Modules/Communications/CommunicationsController.cs),
[viewer](../../frontend/src/audit.tsx),
[shared paging control](../../frontend/src/ui.tsx).
Focused regressions:
[SQL](../../backend.Tests/AuditViewerTests.cs) and
[components](../../frontend/src/audit.test.tsx).
Actor display names remain current account/person names, not historical snapshots.
Entity filters select the primary audited entity; related objects can appear in
the structured change set.

## Automated results

| Command | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | PASS: 152/152 against isolated SQL Server 2022 using .NET 10; includes 11 new viewer tests. TRX retained under `artifacts\tests`. |
| `npm run lint` | PASS, no warnings. |
| `npm run format:check` | PASS. Covers the repository's configured formatting scope. |
| `npm run typecheck` | PASS. |
| `npm test` | PASS: 135/135 across 12 files, including all six viewer tests. |
| `npm run test:server` | PASS: 4/4. The connection-refused output is the expected negative-path test. |
| `npm run api:check` | PASS: generated TypeScript matches OpenAPI. |
| `npm run build` | PASS: production Next.js build. |
| `docker compose ... build backend frontend` | PASS: production application images rebuilt; dependency-install layers reused from cache. |
| `git diff --check` | PASS. |

Frontend commands run from `frontend`. Host Node 26 requires
`NODE_OPTIONS=--no-experimental-webstorage` for Vitest/JSDOM; the Docker build
also passed with the project's pinned Node 24 image. The host SDK is .NET 9,
so OpenAPI was regenerated with the .NET 10 SDK container using the same
settings as `scripts\Update-OpenApi.ps1`, then `npm run api:generate`.
The generated OpenAPI and TypeScript changes contain only the eight new audit
query parameters.

The SQL suite also preserves:
`RequiredAuditFamiliesCaptureActorEntityChangesOutcomeAndCorrelation`,
`ScheduledAuditUsesSystemAndPerRunCorrelationAndPreservesFailureAfterRollback`,
`ReadingCorrectionsAreAppendOnlyConcurrentSafeAndDriveBilling`, and
`AuditAndIssuedRecordsCannotBeModifiedEvenWithRawSql`.

## Actual deployed browser and storage checks

The local application is available at <https://localhost:8090/audit>.
Only backend and frontend were recreated with `--no-deps`; no bootstrap,
seed, password reset, volume deletion or SQL-container replacement occurred.
All eight existing accounts remain. Both frontend
`https://localhost:8090/health/ready` and backend
`https://localhost:8080/health/ready` returned 200.

Running containers were checked against the rebuilt image IDs:

| Service | Verified image ID |
|---|---|
| Backend | `sha256:7a85bd1f41bec20985ea783d39a299c403a126829dfaeb82f404f5d357cbedc7` |
| Frontend | `sha256:781d5b1bc628401cd7fbb87dafa4c49dc6e073c28360ab4f715db19aeb5a2dd1` |

A real Microsoft Edge headless session, with an isolated temporary profile,
signed in using the existing local administrator and exercised the deployed
Next.js screen and API against the retained development SQL database.
Assertions checked visible controls, global scope, bounded pages and total,
page-two network request/response, actor filtering, reset to page one,
combined entity/actor/action/same-day UTC filters, oldest ordering and a
nonmatching query returning zero results. The temporary session was signed
out and the browser/profile removed.

This screenshot is the actual deployed application with synthetic development
data, not a mock-rendered component:

![Deployed audit viewer with combined filters and expanded structured changes](evidence/m7-03-audit-viewer.png)

## Validate in the UI without API commands

1. Sign in as an administrator and open **Audit & export**.
2. Select **All records** in **Audit building** to include sign-ins and failed
   attempts that have no building. Select one building to narrow the feed.
3. Enter an entity type shown in a row, an actor name/account GUID or `System`,
   and an action fragment such as `published`. Select a From and Through date
   in UTC, then **Apply filters**. All criteria combine.
4. Expand **View change set** to follow the object's changes. The primary
   entity ID and correlation ID remain visible beside the outcome and actor.
5. Choose **Oldest first** to follow the event sequence. Search a correlation
   ID to find related events within the current scope and filters.
6. With more than 25 matching records, select **Next** and change the page
   size. The server returns the requested page and matching total; changing
   filters or size returns to page one.
7. Select **Clear filters**. Check a deliberately nonexistent search for the
   empty state, and a reversed date range for the validation message.
8. As a manager, select one of your buildings in the main selector. The audit
   screen has no global-scope control; server authorization still denies
   another building even if a request is edited.

## Boundaries and integration

Implementation, automated tests and the local administrator browser flow are
verified. Human review, CI and merge into preview are separate from those
results. The issue stays open until the engineer approves closure. The project
board remains unreadable with the current token's scopes; issue #69 and the
engineer's supplied requirements were used instead.

Open PR #299 changes announcement lifecycle handling in the same controller
and generated contracts, not the audit method. Regenerate the contracts after
integration if that PR merges first. PR #300 has no overlapping changed files.
The branch revisions above were rechecked before review preparation.

This is M7-03 viewer delivery, not a declaration that the entire M7 milestone
or Scenarios A/B have received release acceptance. Existing M7-01 capture
tests remain passing, but no new full production Scenario A/B or live Entra
flow was executed. Manager authorization was verified with real SQL-backed
API tests and component role/scope tests, not a separate live manager browser
session. The previously identified reading-correction authoring form is
separate work and is not included here. No new dependencies, migrations,
cache, identity provider, persistence mechanism or deployment architecture
were introduced; ADR 007 remains Proposed.
