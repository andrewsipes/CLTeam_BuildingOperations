import { connection } from "next/server";
import App from "../../App";
import { isWorkOrderId } from "../../work-order-navigation";
import { isLeaseId, isWorkspaceScreen } from "../../workspace-navigation";

export default async function SignInPage({
  searchParams,
}: PageProps<"/sign-in">) {
  await connection();
  const { next, expired, repair, buildingId, leaseId } = await searchParams;
  return (
    <App
      signInPage
      sessionExpired={expired === "1"}
      workspacePath={isWorkspaceScreen(next) ? `/${next}` : "/"}
      workOrderId={
        next === "work-orders" && isWorkOrderId(repair) ? repair : undefined
      }
      leaseId={next === "residents" && isLeaseId(leaseId) ? leaseId : undefined}
      initialBuildingId={
        isWorkspaceScreen(next) && typeof buildingId === "string"
          ? buildingId
          : undefined
      }
    />
  );
}
