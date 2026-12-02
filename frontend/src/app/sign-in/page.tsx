import { connection } from "next/server";
import App from "../../App";

export default async function SignInPage() {
  await connection();
  return <App signInPage />;
}
