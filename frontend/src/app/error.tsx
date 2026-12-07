"use client";

import { RouteStatus } from "../route-status";

export default function ErrorPage({ reset }: { reset: () => void }) {
  return (
    <main>
      <RouteStatus status={500} retry={reset} />
    </main>
  );
}
