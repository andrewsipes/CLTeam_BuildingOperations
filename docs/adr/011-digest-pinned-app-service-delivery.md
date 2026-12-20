# ADR 011: Deploy verified image pairs directly to App Service

- Status: Proposed
- Scope: [OPS-C05 (#120)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/120)

## Decision

Extend the existing publication workflow with a default-on deployment job
and a pause switch for each target. Pass
the registry digests from the verified pull; never redeploy a mutable tag.
Send the current Preview branch to the two staging slots and validated
Main release tags to the two production apps. Reuse the existing GitHub
environments and approvals, but use separate App Service deployment identities
distinct from both the registry publishers and hosted SQL probes.

Do not swap slots or rewrite App Service settings, identities or networking.
Verify deploy identity access to both destination configurations before SQL,
then verify hosted migration history before deploying. Only apply the reviewed
forward batch with an explicit per-target opt-in after compatibility or
maintenance-window review. Dedicated migrators have narrowly scoped
[database grants](../operations/app-service-delivery.md#migration-identity-setup-2026-12-16)
and never run as the API. The existing SQL probe identity manages temporary
runner firewall rules under a distinct migration prefix but keeps read-only
SQL grants. Preserve the independent probe. App Service updates are not
atomic across the pair. After successful SQL, a firewall cleanup failure
remains visible but does not stop the matching rollout. Never automatically
roll back SQL.

## Consequences

The GitHub environment, not the job or client ID, is the OIDC trust boundary.
Restrict its eligible refs and require independent Production approval.
Monitor the first deployment to each target. Use the [hosted deployment runbook](../operations/app-service-delivery.md)
to verify and recover the exact pair. Resource provisioning and drift
detection (#176) remain separate. Non-cacheable liveness responses from both
containers identify the verified delivery build before smoke checks run.
This adds operational response headers, not business API or data-model changes.

## Shared Basic hosting follow-up (2026-12-19, proposed)

For the capstone budget, retire the two staging slots and consolidate on
one shared Basic Linux plan, the two existing main sites and the retained
Preview SQL database. Both Preview pushes and approved Release tags can
update these same sites; the main URL no longer implies Release-only
content. Use one queue for both paths and retain their distinct OIDC
identities and approval rules. Shared site and database scopes mean there
is no Preview/Release runtime isolation. This decision does not alter the
business API, schema, or application authorization model.
