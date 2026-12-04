import { connection } from "next/server";
import App from "../../App";

export default async function SignInPage({
  searchParams,
}: PageProps<"/sign-in">) {
  await connection();
  const { next, expired } = await searchParams;
  return (
    <App
      signInPage
      sessionExpired={expired === "1"}
      workspacePath={
        next === "notifications" || next === "work-orders" ? `/${next}` : "/"
      }
    />
  );
}
