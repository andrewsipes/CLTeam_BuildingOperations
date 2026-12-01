import { environmentConfig } from "../../../runtime-config.cjs";

export async function GET() {
  try {
    return Response.json(environmentConfig(process.env), {
      headers: { "Cache-Control": "no-store" },
    });
  } catch (error) {
    console.error("Invalid public frontend configuration:", error);
    return new Response("Application configuration is incomplete.", {
      status: 500,
      headers: { "Cache-Control": "no-store" },
    });
  }
}
