import { connection } from "next/server";
import App from "../../App";

export default async function NotificationsRoute() {
  await connection();
  return <App workspacePath="/notifications" />;
}
