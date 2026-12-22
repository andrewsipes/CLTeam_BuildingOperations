import { notFound } from "next/navigation";
import { connection } from "next/server";
import App from "../../App";
import { isLeaseId, isWorkspaceScreen } from "../../workspace-navigation";

export default async function WorkspacePage({
  params,
  searchParams,
}: PageProps<"/[surface]">) {
  const [{ surface: screen }, { buildingId, leaseId }] = await Promise.all([
    params,
    searchParams,
  ]);
  if (!isWorkspaceScreen(screen)) notFound();
  if (screen === "residents" && leaseId !== undefined && !isLeaseId(leaseId))
    notFound();
  await connection();
  return (
    <App
      workspacePath={`/${screen}`}
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
      leaseId={
        screen === "residents" && isLeaseId(leaseId) ? leaseId : undefined
      }
    />
  );
}
