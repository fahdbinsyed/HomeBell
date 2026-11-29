/**
 * BFF proxy (ADR-0016): /api/hb/v1/* → HomeBell API /v1/*, with the session held in an encrypted
 * httpOnly cookie. Used when NEXT_PUBLIC_HB_API_MODE=real; mock mode never reaches this route.
 * Server-only env: HB_API_BASE_URL, HB_SESSION_SECRET (see .env.example).
 */
import { createBffHandler } from '@homebell/web-core/bff';

export const dynamic = 'force-dynamic';

let handler: ((request: Request) => Promise<Response>) | null = null;

function handle(request: Request): Promise<Response> {
  handler ??= createBffHandler({
    app: 'platform',
    apiBaseUrl: process.env.HB_API_BASE_URL ?? 'http://localhost:5080',
    secret: process.env.HB_SESSION_SECRET ?? '',
    handoffSecret: process.env.HB_HANDOFF_SECRET,
  });
  return handler(request);
}

export const GET = handle;
export const POST = handle;
export const PUT = handle;
export const PATCH = handle;
export const DELETE = handle;
