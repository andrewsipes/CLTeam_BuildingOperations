import { connection } from "next/server";
import App from "../../App";

export default async function WorkOrdersRoute() {
  await connection();
  return <App workspacePath="/work-orders" />;
}
