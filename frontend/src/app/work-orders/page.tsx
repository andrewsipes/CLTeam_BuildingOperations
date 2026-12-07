import { connection } from "next/server";
import App from "../../App";

export default async function WorkOrdersRoute({
  searchParams,
}: PageProps<"/work-orders">) {
  await connection();
  const { buildingId } = await searchParams;
  return (
    <App
      workspacePath="/work-orders"
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
    />
  );
}
