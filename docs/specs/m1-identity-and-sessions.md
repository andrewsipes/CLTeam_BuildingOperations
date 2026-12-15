# Feature spec: M1 identity, roles, and sessions (retrospective)

- Requirements: [M1 (#1)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/1);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [session implementation](../../backend/Shared/SessionAuthentication.cs),
  [authorization and resource scope](../../backend/Shared/Access.cs),
  [identity administration](../../backend/Modules/Identity/IdentityController.cs).

## Problem and scope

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
