import { notFound } from "next/navigation";
import { connection } from "next/server";
import App from "../../App";
import { isWorkspaceScreen } from "../../workspace-navigation";

export default async function WorkspacePage({
  params,
  searchParams,
}: PageProps<"/[surface]">) {
  const [{ surface: screen }, { buildingId }] = await Promise.all([
    params,
    searchParams,
  ]);
  if (!isWorkspaceScreen(screen)) notFound();
  await connection();
  return (
    <App
      workspacePath={`/${screen}`}
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
    />
  );
}
