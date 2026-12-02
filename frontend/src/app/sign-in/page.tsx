import { connection } from "next/server";
import App from "../../App";

export default async function SignInPage({
  searchParams,
}: PageProps<"/sign-in">) {
  await connection();
  const { next } = await searchParams;
  return (
    <App
      signInPage
      workspacePath={
        next === "notifications" || next === "work-orders" ? `/${next}` : "/"
      }
    />
  );
}
