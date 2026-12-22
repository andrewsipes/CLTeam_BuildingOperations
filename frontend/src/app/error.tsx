"use client";

import { useContext } from "react";
import { RouteStatus } from "../route-status";
import { WorkspaceLayoutContext } from "../workspace-layout";

export default function ErrorPage({ retry }: { retry: () => void }) {
  const workspace = useContext(WorkspaceLayoutContext);
  return (
    <main>
      <RouteStatus
        status={500}
        retry={() => {
          workspace?.cache.clear();
          retry();
        }}
      />
    </main>
  );
}
