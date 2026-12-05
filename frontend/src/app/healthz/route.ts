/**
 * Liveness probe for the hosting platform (Render's healthCheckPath).
 * Answers from the Next.js server alone: no page render, no API call, so a
 * sleeping or slow API never marks the website as down. For the API's state
 * see /api/site-status (used by the /status page).
 */
export const dynamic = "force-dynamic";

export function GET() {
  return new Response("ok", {
    status: 200,
    headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store" },
  });
}
