import { environmentConfig } from "../../../runtime-config.cjs";
import { createProblem, logFailure } from "../../../http-errors.cjs";

export async function GET() {
  try {
    return Response.json(environmentConfig(process.env), {
      headers: { "Cache-Control": "no-store" },
    });
  } catch (error) {
    const problem = createProblem(
      500,
      "Application configuration is incomplete.",
    );
    logFailure("configuration", error, problem.body.traceId);
    return Response.json(problem.body, {
      status: 500,
      headers: problem.headers,
    });
  }
}
