# Feature spec: M1 identity, roles, and sessions (retrospective)

- Requirements: [M1 (#1)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/1);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [session implementation](../../backend/Shared/SessionAuthentication.cs),
  [authorization and resource scope](../../backend/Shared/Access.cs),
  [identity administration](../../backend/Modules/Identity/IdentityController.cs).

## Problem and scope

### M1-03 person-contact extension (2026-12-14)

The engineer explicitly requires both email and phone on every person.
`Person` owns DisplayName, Email and Phone; an optional `UserAccount` owns
sign-in identity/enabled state, and independent scoped `RoleAssignment` rows
grant additive access. Creating a person or household member creates neither
an account nor a role. Changing contacts changes neither sign-in identity nor
grants. Shared contact details are valid; login identity and PersonId account
uniqueness remain enforced by SQL, including concurrent provisioning.

Administrators use `POST /api/v1/people`, `GET /api/v1/people` and the new
`PUT /api/v1/people/{id}`. Building managers retain scoped people creation and
editing. Create requests require DisplayName, Email (max 254; email format)
and Phone (max 50; phone format). Updates additionally require the current
8-byte Version, returned with contacts on person responses. Even an unchanged
edit performs the version check; a stale edit returns `409 concurrent_change`.
Missing/blank/malformed/oversized contacts return correlated validation
ProblemDetails (`400`) without partial writes. Duplicate account/person and
external-identity checks return `409 account_exists` or `identity_in_use`;
SQL unique-index races retain the existing `409 duplicate` contract.

This intentionally changes older create payloads lacking contacts and older
building-person update payloads lacking Version. The UI, OpenAPI/client and
fixtures change together; no ETag or idempotency-header support is implied.
Contact values are redacted in audit changes. Account disable preserves the
person, memberships and grants while blocking access through existing session
revocation behavior. See [focused SQL tests](../../backend.Tests/PersonIdentityTests.cs)
and [UI tests](../../frontend/src/permissions.test.tsx).

### M1-03 selected-contact administration (2026-12-15)

People & access replaces the duplicate people/account tables and always-open
account forms with two vertically stacked modules: Management above Residents.
Each has its own search box at the top and an all-matches contact dropdown with
View and Edit buttons on the right (wrapping below on a narrow phone).
Changing the selection does not open a dialog or retrieve details. View opens
the selected contact's details; Edit opens its contact form directly, without
repeating the read-only summary and account actions above it.
Search changes clear that module's selection; neither affects the other
module. Actions are disabled without a valid selection, during loading, on
lookup errors, or when a refresh removes the selected contact. Name and email
labels distinguish contacts with duplicate names without using names as keys.
Opening a contact shows one modal dialog with contact editing, role management,
and enable/disable actions. Accountless contacts instead offer local-login
creation when enabled or explicit Entra linking. Both actions target the selected
person without another person dropdown. An Add a contact button above both
directories opens a separate creation dialog with the required contact fields.
Role editing stays inside the selected-contact dialog, without nested modals.
Dialogs contain keyboard focus, close with Escape or their close/cancel button,
and return focus to the opener (or the top Add a contact button if it vanished).
The background does not scroll while a dialog is open. Cancelling creation
discards the form. While creation is saving, dismissal and duplicate submission
are blocked; a failed save retains the values, while success opens the newly
created contact. A response arriving after navigation away must not reopen it.

- **Management:** Administrator, BuildingManager or Technician grants, or a
  recorded unit ownership. Disabled accounts remain discoverable for repair.
- **Residents:** Resident grants, recorded household membership, or no management
  classification. The last case is labelled an unassigned contact, not an
  asserted resident, so new people and roleless accounts remain accessible.
- These are overlapping directory groups, not permission roles. Ownership and
  household membership include historical/current/future records; labels say
  recorded owner rather than current owner. Dated relationship editing remains
  in Residents & leases. Group lookup does not provision access or alter data.

Admin-only `GET /people` adds optional `group=management|residents` and `q`
(name, email, phone or local username) before stable name/ID pagination.
Existing contact fields are preserved; responses add `isOwner`, `isResident`
and an optional account summary (ID, enabled state, version, local username).
`GET /people/{id}` returns the same projection for the selected contact, or 404.
Neither exposes ObjectId, password hashes, sessions or authentication secrets.
Searches retain duplicate names and return off-page matches. Detail selection
is independent of the current search page; obsolete read responses cannot
replace a newer selection. Mutations refresh the groups and selected contact,
and existing versioned writes and self-protection rules remain unchanged.
Failed reads remain errors with retry, not empty lists or missing accounts.

### M1-03 deletion and page-free selection (2026-12-15 follow-up)

The directories have no Previous/Next controls or page numbers. They reuse the
typed all-pages reader with bounded 100-row API batches, completing every matching
batch before enabling the dropdown. Search still runs server-side before batching.
Failure in any batch shows a retryable error, never a successful partial dropdown.

The engineer chose to remove contacts while retaining history. The edit pop-up
therefore offers **Delete contact** with explicit confirmation: the contact leaves
active people/resident/technician selectors, its optional account is disabled, and
all unrevoked sessions are revoked. The person row, credentials, roles, ownerships,
memberships, repairs and financial history remain for historical joins. This is
logical deletion, not erasure or termination of dated ownership/tenancy records.
Historical screens may still display the retained name. No restore action is
provided; creating a new contact does not transfer old history or reuse reserved
login identities.

Administrator-only `DELETE /people/{id}` requires the current 8-byte JSON Version
and returns 204. A stale version returns `409 concurrent_change` with no partial
deletion/account/session/audit changes; repeated or missing targets return 404.
Deleting one's own person returns `409 self_delete`, including a direct API call.
The UI disables that action by person ID, blocks overlapping save/delete and
duplicate deletes, and prevents dismissal while a write is pending. Cancelled
confirmation sends nothing; a failed delete preserves the draft and exposes retry
and refresh. Successful deletion closes the dialog and refreshes both groups.
Deleted contacts cannot be edited, provisioned, invited, selected for new
membership/ownership, or re-enabled through account status (`409 contact_deleted`).
Session creation, validation and account authorization also require a nondeleted
person. `People.DeletedAt` and its audit change are the retained deletion marker.
Deletion and account provisioning/invitation hold the same contact-row update
lock through commit. This prevents a concurrent creation from leaving an enabled
account behind a deleted contact, whichever operation reaches the row first.

Users need secure sign-in and access only to their assigned work and data.
Administrators manage access; building managers can provision eligible
residents in their buildings. There is no public registration.

## Acceptance criteria and current evidence

- **M1-01:** Local password sign-in is a development/test path. Preview uses
  server-side Entra code/PKCE and revocable SQL-backed sessions, not bearer
  tokens in browser storage. Cookies are HttpOnly/Secure/SameSite; mutations
  require CSRF protection. Default idle and maximum lifetimes are 30 and
  60 minutes, respectively. Logout and account disable invalidate access.
- **M1-02–06:** Four additive roles apply to server-side resource scope.
  Administrator access does not implicitly grant manager, resident, or
  technician mutations. Person, account, and role grants are separate.
  Managers can invite a resident within scope, not grant arbitrary roles or
  take over an existing account. UI navigation and actions reflect those
  grants but do not replace API enforcement.
- **Not established:** final profile/preferences and optional MFA/passkey
  scope; a deployed, real-tenant walkthrough for each role and protected
  route. [FE-C03](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/89)
  remains separate from the identity implementation.

## API contract

Under `/api/v1`, `GET /me` returns the signed-in account and roles.
`GET /auth/session` and `/auth/csrf`, `POST /auth/login` and `/auth/logout`,
and `GET /auth/microsoft` support the session flows. Account and grant
management runs through `/accounts`, `/accounts/{id}/roles`, and
`/accounts/{id}/status`; mutations enforce the applicable role, scope, and
version. See [OpenAPI](../openapi/v1.json).

**BE-C04 update (2026-12-09):** The ASP.NET Core fallback policy requires an
authenticated user unless an endpoint deliberately permits anonymous access.
[`Access`](../../backend/Shared/Access.cs) evaluates the named
[building policies](../../backend/Shared/BuildingAuthorization.cs) against the
building ID resolved by the API, not an asserted caller role. The handler reads
SQL grants for an enabled account: `BuildingManager` requires a manager grant
for that building; `PropertyEditor` also permits administrators. Row-level
query filters for residents and technicians continue to enforce membership
and assignment. The same access rules and HTTP error contracts apply in local
cookie and Entra modes. This does not change identity/session configuration,
the role model, or the database schema.

### SEC-13 contact self-access

The resident dashboard's **My profile & access** widget displays the signed-in
person's stored name, email and phone, alongside existing role assignments.
The [self-profile API](../architecture/api-conventions.md#sec-13-self-service-contact-details)
is read-only and does not change `/me`, person deletion, role scopes or session
handling. The widget shows loading and contact-read failure independently of
the role list and other dashboard modules. Refresh retries the read; switching
accounts discards the previous view state. The API rejects a request when its
expected account differs from the signed-in account. Without cross-tab
messaging, the widget clears contacts on window blur and rechecks on focus.
Contact values are not stored in
browser storage or the workspace cache. See the [privacy and retention design](../operations/privacy-and-retention.md).

**SEC-11 boundary update (2026-12-14):** Microsoft callback rejections now use
generic 401 `microsoft_sign_in_failed` ProblemDetails with the request `traceId`
matching `X-Correlation-ID` and the existing failure audit. Sign-in recovery
guidance and `no-store` remain; provider diagnostics and tokens are not included.
If the client cannot accept ProblemDetails, retain the bodyless 401 and header,
matching central API content negotiation. Both invalid provider tokens and
unprovisioned/disabled accounts retain their existing rejection/session behavior.
This changes only error serialization and sanitized failure logging, not the
identity provider, session or authorization architecture, schema, or SQL access
patterns. The existing model, dictionary and ADRs remain applicable.
See [API error conventions](../architecture/api-conventions.md#authentication-and-frontend-boundaries-sec-11-2026-12-14).

**SEC-05 update (2026-12-15):** Unsafe requests continue to require an
antiforgery token. When an `Origin` header is supplied, the backend also requires
an exact match against the configured `Cors:Origins` allowlist; rejected
requests use the existing generic 400 `invalid_csrf` ProblemDetails. CORS
preflight and mutation tests cover configured and untrusted origins in
[LocalAuthTests](../../backend.Tests/LocalAuthTests.cs). Missing Origin does
not bypass antiforgery validation. This adds no route, cookie, identity,
persistence, or SQL access-pattern change. Deployments must configure the
public frontend origin in `Cors:Origins`.

**SEC-12 update (2026-12-16):** Local password login uses the existing named
fixed-window limiter: ten requests per minute to `POST /api/v1/auth/login`,
with further requests receiving 429. The
[`LocalLoginAllowsSignInAndThrottlesTheEleventhRequest` test](../../backend.Tests/LocalAuthTests.cs)
verifies a valid sign-in, nine subsequent rejected credentials, and throttling
on the eleventh request. The budget is shared within one API process and is not
partitioned by user or client. Dedicated Microsoft challenge throttling and
broader endpoint limits remain outside SEC-12 scope.

## Data changes

Preview adds role and building scope records and a
[ServerSessions migration](../../backend/Migrations/20261201224348_ServerSessions.cs).
Local credentials store password hashes, not plaintext. This spec changes
neither the identity model nor deployment configuration.

## Test cases

[LocalAuthTests](../../backend.Tests/LocalAuthTests.cs) cover CSRF, logout,
idle/absolute expiration, disabled-account access, and scoped local invitations.
[MicrosoftSignInTests](../../backend.Tests/MicrosoftSignInTests.cs) use a
synthetic provider to check session creation and invalid-identity rejection.
[PermissionTests](../../backend.Tests/PermissionTests.cs) cover scoped role
operations, the named building policies, and cross-building denial.
The unfiltered [backend CI job](../../.github/workflows/ci.yml) runs these
tests against disposable SQL Server. Retest the real-tenant and deployed role
flows separately; synthetic provider and cookie tests are not that evidence.
