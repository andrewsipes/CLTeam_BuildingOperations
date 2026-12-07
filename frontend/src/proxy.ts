import { randomBytes } from "node:crypto";
import { NextResponse, type NextRequest } from "next/server";
// proxy.ts (or.js) is Next.js modern version of middleware
// see: https://nextjs.org/docs/app/getting-started/proxy
// The matcher below lists the pages that use a per-request nonce.
export function proxy(request: NextRequest) {
  const nonce = randomBytes(16).toString("base64");
  const devScripts =
    process.env.NODE_ENV === "development" ? " 'unsafe-eval'" : "";
  const policy = [
    "default-src 'self'",
    `script-src 'self' 'nonce-${nonce}' 'strict-dynamic'${devScripts}`,
    "connect-src 'self'",
    "frame-src 'none'",
    "img-src 'self' data:",
    `style-src 'self' 'nonce-${nonce}'`,
    "object-src 'none'",
    "base-uri 'self'",
    "form-action 'self'",
    "frame-ancestors 'none'",
  ].join("; ");
  const headers = new Headers(request.headers);
  headers.set("Content-Security-Policy", policy);
  const response = NextResponse.next({ request: { headers } });
  response.headers.set("Content-Security-Policy", policy);
  response.headers.set("Cache-Control", "no-store");
  return response;
}

export const config = {
  matcher: [
    "/",
    "/sign-in",
    "/notifications",
    "/work-orders/:path*",
    "/dashboard",
    "/properties",
    "/map",
    "/residents",
    "/billing",
    "/announcements",
    "/audit",
    "/administration",
    "/settings",
  ],
};
