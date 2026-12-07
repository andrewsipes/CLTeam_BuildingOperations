import { notFound } from "next/navigation";
import { connection } from "next/server";
import App from "../../../App";
import { isWorkOrderId } from "../../../work-order-navigation";

export default async function WorkOrderRoute({
  params,
  searchParams,
}: PageProps<"/work-orders/[id]">) {
  await connection();
  const [{ id }, { buildingId }] = await Promise.all([params, searchParams]);
  if (!isWorkOrderId(id)) notFound();

  return (
    <App
      workspacePath="/work-orders"
      workOrderId={id}
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
    />
  );
}
