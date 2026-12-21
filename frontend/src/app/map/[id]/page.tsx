import { notFound } from "next/navigation";
import { connection } from "next/server";
import App from "../../../App";
import { isWorkOrderId } from "../../../work-order-navigation";

export default async function UnitRoute({
  params,
  searchParams,
}: PageProps<"/map/[id]">) {
  await connection();
  const [{ id }, { buildingId }] = await Promise.all([params, searchParams]);
  if (!isWorkOrderId(id)) notFound();
  return (
    <App
      workspacePath="/map"
      unitId={id}
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
    />
  );
}
