import { connection } from "next/server";
import App from "../../App";
import { isWorkOrderId } from "../../work-order-navigation";

export default async function SignInPage({
  searchParams,
}: PageProps<"/sign-in">) {
  await connection();
  const { next, expired, repair, buildingId } = await searchParams;
  return (
    <App
      signInPage
      sessionExpired={expired === "1"}
      workspacePath={
        next === "notifications" || next === "work-orders" ? `/${next}` : "/"
      }
      workOrderId={
        next === "work-orders" && isWorkOrderId(repair) ? repair : undefined
      }
      initialBuildingId={
        next === "work-orders" && typeof buildingId === "string"
          ? buildingId
          : undefined
      }
    />
  );
}
