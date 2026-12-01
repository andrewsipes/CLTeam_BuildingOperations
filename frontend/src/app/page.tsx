import { connection } from "next/server";
import App from "../App";

export default async function Home() {
  await connection();
  return <App />;
}
