import { connection } from "next/server";
import App from "../../App";
import { isWorkOrderId } from "../../work-order-navigation";
import { isWorkspaceScreen } from "../../workspace-navigation";

export default async function SignInPage({
  searchParams,
}: PageProps<"/sign-in">) {
  await connection();
  const { next, expired, repair, buildingId, unit } = await searchParams;
  return (
    <App
      signInPage
      sessionExpired={expired === "1"}
      workspacePath={isWorkspaceScreen(next) ? `/${next}` : "/"}
      workOrderId={
        next === "work-orders" && isWorkOrderId(repair) ? repair : undefined
      }
      unitId={next === "map" && isWorkOrderId(unit) ? unit : undefined}
      initialBuildingId={
        isWorkspaceScreen(next) && typeof buildingId === "string"
          ? buildingId
          : undefined
      }
    />
  );
}
