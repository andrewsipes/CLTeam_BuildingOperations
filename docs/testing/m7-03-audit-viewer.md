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

## Local dropdown follow-up (2026-12-08)

Branch `m7-03-audit-filter-dropdowns` starts from preview
`241b0f1792c577fb2311a7e047124a7acbfc932a`. The evidence above describes
the earlier viewer delivery, not a deployment of this follow-up.

Entity type, actor and action are now native dropdowns. Choices come from
`GET /api/v1/audit/filter-options` across the full authorized scope, not the
displayed page. The endpoint shares audit authorization and actor projection;
SQL performs distinct metadata queries rather than downloading the log.
Names plus account IDs distinguish duplicate actor names. System/Anonymous
and account-kind choices appear when represented in the scope. Custom value
preserves the original exact-entity and actor/action text filtering.
Dates remain UTC calendar inputs; entity ID and metadata search remain text.

The four new component tests verify complete server-provided choices,
custom inputs/reset, duplicate names and actor-kind selections, obsolete
scope-response handling, and explicit option-request failures/retry. Existing
combined filtering, UTC dates, paging, role scope and safe details tests remain.
Two SQL tests exercise options beyond page one, deduplication, actor names,
global/building metadata boundaries and unauthorized callers.

| Follow-up validation | Result |
|---|---|
| .NET 10 SDK production backend build and OpenAPI generation | PASS: zero build warnings/errors. |
| Targeted SQL command below, through the isolated test runner | PASS: 14/14, including both new options tests and existing audit capture/filter/paging regressions. |
| `npm run lint` | PASS: no warnings. |
| `npm run format:check` | PASS in the configured formatting scope. |
| `npm run typecheck` | PASS. |
| `npm test` | PASS: 139 tests, including 10 audit viewer component tests. |
| `npm run test:server` | PASS: 4 tests. |
| `npm run api:check` | PASS: generated contract matches. |
| `npm run build` | PASS: production Next.js build. |

Frontend commands ran from `frontend`, with the same host Node/JSDOM
workaround documented above. SQL tests use the repository's isolated
SQL Server/.NET 10 test runner with this targeted test command:

```text
dotnet test backend.Tests/backend.Tests.csproj --configuration Release -p:RunAnalyzersDuringBuild=true --filter "FullyQualifiedName~AuditViewer|FullyQualifiedName~AuditFilterOptions|FullyQualifiedName~RequiredAuditFamiliesCapture" --logger "console;verbosity=normal" --logger trx --results-directory /src/artifacts/tests
```

Passing SQL evidence is retained in
`artifacts/tests/_ef658ed03ab5_2026-12-08_20_26_33_net10.0.trx`.

### Validate the dropdown follow-up

1. Run a local build containing this branch, sign in, and open **Audit & export**.
2. Select an **Entity type**, **Actor** and **Action**, then **Apply filters**.
   The controls do not apply draft selections until Apply.
3. Use an account ID in the Actor option label to distinguish identical names.
   Select System/Anonymous where those records exist.
4. Choose **Custom value...** to enter a name or action fragment, or an exact
   entity type; apply and then clear the filters.
5. Change building scope and confirm the choices reload. Pagination must not
   restrict which choices are available. Refresh reloads both records and choices.
6. Confirm managers cannot browse global or another building's metadata.

No follow-up deployment or live-browser verification is claimed here.
The existing screenshot and running application images remain the earlier
text-filter implementation. No commit, push, PR/issue update or deployment
was performed for this follow-up.

## Preview refresh and local redeployment (2026-12-08)

At the engineer's request, `m7-03-audit-filter-dropdowns` was fast-forwarded
from `241b0f1` to refreshed preview `543c628`. The uncommitted dropdown work
was temporarily preserved and reapplied without conflicts. Preview's
announcement/meter lifecycle fixes and operational documentation are retained.
OpenAPI and TypeScript were regenerated from the combined backend because
a conflict-free textual merge alone did not produce canonical client types.
This section supersedes the earlier follow-up's not-deployed status.

| Post-integration check | Result |
|---|---|
| Isolated SQL audit and incoming lifecycle regressions | PASS: 18/18. |
| `npm run api:check` | PASS after regeneration. |
| `npm run lint` | PASS. |
| `npm test` | PASS: 139/139. |
| `npm run test:server` | PASS: 4/4. |
| Production backend/frontend Docker builds | PASS, using cached CFS dependency layers. Frontend rebuilt after client regeneration. |
| Frontend/backend HTTPS readiness | PASS: both returned 200. |
| Real Edge browser | PASS: native dropdowns, complete API-provided choices, page-two request, actor/combined UTC/action filtering, ordering, empty results, custom fragment and Clear. |
| Database preservation | PASS: same SQL container, eight accounts before and after; no bootstrap or seed. |

The targeted SQL command above additionally selected
`AnnouncementsCanBeEdited`, `InvalidAnnouncementDates`,
`PublishedAnnouncementEdits` and `MeterRetirement`. Its passing TRX is
`artifacts/tests/_e0e78b11c3c8_2026-12-08_20_35_49_net10.0.trx`.

Only the app services were recreated using Compose
`up -d --no-deps --no-build --wait --wait-timeout 180 backend frontend`,
with the existing private environment and HTTPS certificate mounts.
Final verified running image IDs:

| Service | Image ID |
|---|---|
| Backend | `sha256:8694aca798352737c3b56cb0a62299d63c602baa93aafc5f0a4ef6431a289ae9` |
| Frontend | `sha256:130da6b08233fb89c3c7ff1813677ce9305199d2ec2208831d7ba4afe7ffaf26` |

The SQL container remains
`d41c79d55a224cd1aa177383fea2819e46868a00ea8d174e5af6cc9553ee9697`.
The existing application read cache may satisfy Clear without a second network
request; the browser verified cleared controls, restored rows and page one.
The isolated browser signed out and its temporary profile was removed.

![Deployed audit dropdowns with combined filters and structured changes](evidence/m7-03-audit-dropdowns.png)

Validate at <https://localhost:8090/audit> using the existing account.
The dropdown implementation remains uncommitted. No push, PR update,
issue update or remote deployment was performed.

### Publication authorization (2026-12-08)

After the deployment and pagination explanation, the engineer requested a PR.
Preview and main were refreshed and remain at `543c628` and `aab77de`,
respectively. The dropdown follow-up is being submitted into `preview`
with the validation above; no application code changed after those checks.
Issue #69 remains open pending explicit closure approval. Board linkage
cannot be verified with the current token's project permissions.
