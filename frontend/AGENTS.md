<!-- BEGIN:nextjs-agent-rules -->

## This is NOT the Next.js you know

This version has breaking changes — APIs, conventions, and file structure may all differ from your training data. Read the relevant guide in `node_modules/next/dist/docs/` (resolved from this file's directory; in monorepos the `next` package may not be visible from the repo root) before writing any code. Heed deprecation notices.

This block is written and re-added by `next dev` — verify at `node_modules/next/dist/server/lib/generate-agent-files.js`. Removing it from a diff only re-creates the uncommitted change; committing it with your work keeps the tree clean.

<!-- END:nextjs-agent-rules -->

## Workspace routing

Keep the route names, legacy bookmark behavior, and session-return destinations
in sync. Reuse the existing role and building checks for visibility; the API
still authorizes every request. Scope PRs by feature and include its tests and
docs. For routing changes, provide a reproducible local HTTPS and synthetic
role smoke test, including direct allowed and denied visits, sign-in return,
and any affected legacy bookmarks.
