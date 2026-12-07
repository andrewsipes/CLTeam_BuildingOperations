import { connection } from "next/server";
import App from "../../App";

export default async function NotificationsRoute({
  searchParams,
}: PageProps<"/notifications">) {
  await connection();
  const { buildingId } = await searchParams;
  return (
    <App
      workspacePath="/notifications"
      initialBuildingId={
        typeof buildingId === "string" ? buildingId : undefined
      }
    />
  );
}
