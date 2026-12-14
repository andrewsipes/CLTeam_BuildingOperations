<!-- BEGIN:nextjs-agent-rules -->

## This is NOT the Next.js you know

This version has breaking changes — APIs, conventions, and file structure may all differ from your training data. Read the relevant guide in `node_modules/next/dist/docs/` (resolved from this file's directory; in monorepos the `next` package may not be visible from the repo root) before writing any code. Heed deprecation notices.

This block is written and re-added by `next dev` — verify at `node_modules/next/dist/server/lib/generate-agent-files.js`. Removing it from a diff only re-creates the uncommitted change; committing it with your work keeps the tree clean.

<!-- END:nextjs-agent-rules -->

## Workspace routing

Keep the route names, legacy bookmark behavior, and session-return destinations
in sync. Reuse the existing role and building checks for visibility; the API
still authorizes every request. Scope PRs by feature and include its tests and
docs. For routing changes, provide a reproducible local HTTP and synthetic
role smoke test, including direct allowed and denied visits, sign-in return,
and any affected legacy bookmarks.

## PR visual evidence

Embed screenshots of the working frontend directly in the PR description
for frontend changes. Use synthetic data, descriptive alt text, and image
Markdown (`![Description](image-url)`), not just links. Verify the images
render in the PR body. For view-state changes, show the relevant states,
such as loading, empty, error, and populated. If a change has no visible
behavior, explain why screenshots do not apply.

## Data-backed views

Apply the root [requirement and architecture rules](../AGENTS.md#specs-and-architecture).
For FE-C04 (#90), use the typed API client and workspace cache where applicable,
and verify loading, empty, error, and populated states for each independently
loaded dataset. Keep scope selection, access denial, and not-found distinct
from empty results. Keep credentials and tokens out of browser storage
(ARC-05); follow the shared form patterns for FE-C05 (#91) where applicable.

## Architecture documentation

Follow the root [Specs and architecture](../AGENTS.md#specs-and-architecture)
rules for every change, including frontend-only work. Update affected rendering,
routing, authentication, caching, and deployment architecture documents and ADRs
in the same change. Review the [data model](../docs/architecture/data-model.md)
and [dictionary](../docs/architecture/data-dictionary.md) for persistence or
access-pattern impact; update them when affected, or record why they remain
accurate. A UI layout must never be documented as granting API authorization.
