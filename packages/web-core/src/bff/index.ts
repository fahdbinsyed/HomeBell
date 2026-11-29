/**
 * Backend-for-frontend proxy for the School Dashboard and Platform Portal (ADR-0016). Server-only:
 * import it from a Next.js route handler (`app/api/hb/[...path]/route.ts`), never from client code.
 *
 * - `/api/hb/v1/*` → `${apiBaseUrl}/v1/*`, adding the bearer token from the session cookie.
 * - The token pair lives in an AES-GCM encrypted, httpOnly cookie. Browser JavaScript never sees it:
 *   `tokens` in `/v1/auth/*` responses are captured and blanked; any other `tokens` (support sessions)
 *   are blanked too.
 * - Refresh happens here, once per session at a time (single-flight), so parallel requests never
 *   replay a rotated refresh token and trip reuse detection.
 * - CSRF: double-submit cookie; mutating requests must send `X-CSRF-Token` equal to the cookie.
 * - Support hand-off (platform → school, separate origins): the platform BFF turns the support-session
 *   tokens into a sealed `handoffCode` (60 s, single use, key `HB_HANDOFF_SECRET` shared by both BFFs);
 *   the school app reads it from the URL fragment and redeems it at `POST /api/hb/support/redeem`,
 *   which sets the school session cookie. Tokens never reach browser JavaScript.
 */

export interface BffOptions {
  /** API origin, e.g. "http://localhost:5080". */
  apiBaseUrl: string;
  /** Secret used to derive the cookie encryption key (≥ 32 characters). */
  secret: string;
  /** App name used in cookie names, so apps sharing a host (localhost ports) keep separate sessions. */
  app: 'school' | 'platform';
  /** Use `__Host-` cookies with `Secure` (default true; browsers allow Secure on http://localhost). */
  secureCookies?: boolean;
  /**
   * Shared secret (≥ 32 characters) for platform → school support hand-off codes. Same value in both
   * BFFs. Without it the platform BFF issues no `handoffCode` and the school BFF refuses redemption.
   */
  handoffSecret?: string;
}

interface HandoffPayload {
  s: SessionTokens;
  tenantId: string;
  exp: number;
  n: string;
}

interface SessionTokens {
  at: string;
  atExp: number;
  rt: string;
  rtExp: number;
  sid: string;
}

interface TokenPairWire {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
  sessionId: string;
}

const PREFIX = '/api/hb';
const HANDOFF_TTL_MS = 60_000;
const HANDOFF_AAD = new TextEncoder().encode('hb_support_handoff:school');
const REFRESH_EARLY_MS = 30_000;
const REFRESH_REUSE_MS = 30_000;
const FORWARD_REQUEST_HEADERS = [
  'accept',
  'accept-language',
  'content-type',
  'idempotency-key',
  'if-match',
  'if-none-match',
  'x-request-id',
];
const DROP_RESPONSE_HEADERS = new Set([
  'set-cookie',
  'content-encoding',
  'content-length',
  'transfer-encoding',
  'connection',
  'keep-alive',
]);
const MUTATING = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

const enc = new TextEncoder();
const dec = new TextDecoder();

const b64url = (bytes: Uint8Array): string => {
  let bin = '';
  for (const b of bytes) bin += String.fromCharCode(b);
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
};
const fromB64url = (s: string): Uint8Array<ArrayBuffer> => {
  const bin = atob(s.replace(/-/g, '+').replace(/_/g, '/'));
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
};

const problem = (status: number, code: string, title: string, detail?: string): Response =>
  new Response(
    JSON.stringify({
      type: 'about:blank',
      title,
      status,
      code,
      ...(detail ? { detail } : {}),
      traceId: `bff-${crypto.randomUUID()}`,
    }),
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );

function parseCookies(header: string | null): Map<string, string> {
  const out = new Map<string, string>();
  for (const part of (header ?? '').split(';')) {
    const i = part.indexOf('=');
    if (i > 0) out.set(part.slice(0, i).trim(), decodeURIComponent(part.slice(i + 1).trim()));
  }
  return out;
}

/**
 * Hand-off codes already redeemed (nonce → expiry). Per process: with several school BFF instances a
 * code could be redeemed once per instance within its 60 s life (ADR-0020; shared store before production).
 */
const redeemedHandoffs = new Map<string, number>();

/** Refreshes in flight or just finished, keyed by the refresh token they consumed. */
const refreshes = new Map<string, { promise: Promise<SessionTokens | null>; at: number }>();

export function createBffHandler(options: BffOptions) {
  if (!options.secret || options.secret.length < 32)
    throw new Error('HB_SESSION_SECRET must be set (at least 32 characters) for the BFF.');
  const api = options.apiBaseUrl.replace(/\/+$/, '');
  const secure = options.secureCookies ?? true;
  const sessionCookie = `${secure ? '__Host-' : ''}hb_${options.app}_session`;
  const csrfCookie = `${secure ? '__Host-' : ''}hb_${options.app}_csrf`;
  const attrs = `Path=/; SameSite=Lax${secure ? '; Secure' : ''}`;

  const keyPromise = crypto.subtle
    .digest('SHA-256', enc.encode(options.secret))
    .then((raw) => crypto.subtle.importKey('raw', raw, 'AES-GCM', false, ['encrypt', 'decrypt']));
  const aad = enc.encode(sessionCookie);
  const handoffKey =
    options.handoffSecret && options.handoffSecret.length >= 32
      ? crypto.subtle
          .digest('SHA-256', enc.encode(`handoff:${options.handoffSecret}`))
          .then((raw) =>
            crypto.subtle.importKey('raw', raw, 'AES-GCM', false, ['encrypt', 'decrypt']),
          )
      : null;

  async function sealHandoff(p: HandoffPayload): Promise<string | null> {
    if (!handoffKey) return null;
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const ct = await crypto.subtle.encrypt(
      { name: 'AES-GCM', iv, additionalData: HANDOFF_AAD },
      await handoffKey,
      enc.encode(JSON.stringify(p)),
    );
    const out = new Uint8Array(12 + ct.byteLength);
    out.set(iv);
    out.set(new Uint8Array(ct), 12);
    return b64url(out);
  }

  async function openHandoff(code: string): Promise<HandoffPayload | null> {
    if (!handoffKey || code.length > 8192) return null;
    try {
      const raw = fromB64url(code);
      const pt = await crypto.subtle.decrypt(
        { name: 'AES-GCM', iv: raw.slice(0, 12), additionalData: HANDOFF_AAD },
        await handoffKey,
        raw.slice(12),
      );
      return JSON.parse(dec.decode(pt)) as HandoffPayload;
    } catch {
      return null;
    }
  }

  async function seal(s: SessionTokens): Promise<string> {
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const ct = await crypto.subtle.encrypt(
      { name: 'AES-GCM', iv, additionalData: aad },
      await keyPromise,
      enc.encode(JSON.stringify(s)),
    );
    const out = new Uint8Array(12 + ct.byteLength);
    out.set(iv);
    out.set(new Uint8Array(ct), 12);
    return b64url(out);
  }

  async function unseal(value: string | undefined): Promise<SessionTokens | null> {
    if (!value) return null;
    try {
      const raw = fromB64url(value);
      const pt = await crypto.subtle.decrypt(
        { name: 'AES-GCM', iv: raw.slice(0, 12), additionalData: aad },
        await keyPromise,
        raw.slice(12),
      );
      const s = JSON.parse(dec.decode(pt)) as SessionTokens;
      return s.rtExp > Date.now() ? s : null;
    } catch {
      return null; // tampered, old key, or malformed: treat as signed out
    }
  }

  const fromWire = (t: TokenPairWire): SessionTokens => ({
    at: t.accessToken,
    atExp: Date.parse(t.accessTokenExpiresAt),
    rt: t.refreshToken,
    rtExp: Date.parse(t.refreshTokenExpiresAt),
    sid: t.sessionId,
  });

  const isTokenPair = (v: unknown): v is TokenPairWire =>
    !!v &&
    typeof v === 'object' &&
    typeof (v as TokenPairWire).accessToken === 'string' &&
    typeof (v as TokenPairWire).refreshToken === 'string';

  function refresh(s: SessionTokens, forwardFor: string | null): Promise<SessionTokens | null> {
    const now = Date.now();
    for (const [k, v] of refreshes) if (now - v.at > REFRESH_REUSE_MS) refreshes.delete(k);
    const existing = refreshes.get(s.rt);
    if (existing) return existing.promise;
    const promise = (async () => {
      const res = await fetch(`${api}/v1/auth/refresh`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Accept: 'application/json',
          ...(forwardFor ? { 'X-Forwarded-For': forwardFor } : {}),
        },
        body: JSON.stringify({ refreshToken: s.rt }),
      }).catch(() => null);
      if (!res?.ok) return null;
      const body: unknown = await res.json().catch(() => null);
      return isTokenPair(body) ? fromWire(body) : null;
    })();
    refreshes.set(s.rt, { promise, at: now });
    return promise;
  }

  return async function handle(request: Request): Promise<Response> {
    const url = new URL(request.url);
    const rest = url.pathname.startsWith(PREFIX) ? url.pathname.slice(PREFIX.length) : '';
    const cookies = parseCookies(request.headers.get('cookie'));
    const setCookies: string[] = [];
    let csrf = cookies.get(csrfCookie);

    // GET /api/hb/csrf: issues the CSRF cookie before the first mutating request (e.g. sign-in).
    if (rest === '/csrf' && request.method === 'GET') {
      const headers = new Headers({ 'Cache-Control': 'no-store' });
      if (!csrf)
        headers.append(
          'Set-Cookie',
          `${csrfCookie}=${b64url(crypto.getRandomValues(new Uint8Array(24)))}; ${attrs}`,
        );
      return new Response(null, { status: 204, headers });
    }
    const isRedeem = rest === '/support/redeem' && request.method === 'POST';
    if (!rest.startsWith('/v1/') && !isRedeem) return problem(404, 'NOT_FOUND', 'Not found');

    if (MUTATING.has(request.method)) {
      const origin = request.headers.get('origin');
      if (origin && origin !== url.origin)
        return problem(403, 'FORBIDDEN', 'Request blocked', 'Cross-origin request.');
      const sent = request.headers.get('x-csrf-token');
      if (!csrf || !sent || sent !== csrf)
        return problem(403, 'FORBIDDEN', 'Request blocked', 'Missing or invalid CSRF token.');
    }

    // POST /api/hb/support/redeem {code}: school app only. Exchanges a platform hand-off code for the
    // support session cookie (replacing any session this browser had in the school app).
    if (isRedeem) {
      if (options.app !== 'school') return problem(404, 'NOT_FOUND', 'Not found');
      const body = (await request.json().catch(() => null)) as { code?: unknown } | null;
      const payload = typeof body?.code === 'string' ? await openHandoff(body.code) : null;
      const now = Date.now();
      for (const [n, exp] of redeemedHandoffs) if (exp < now) redeemedHandoffs.delete(n);
      if (!payload || payload.exp < now || redeemedHandoffs.has(payload.n))
        return problem(
          400,
          'VALIDATION_FAILED',
          'Support link is invalid or has expired',
          'Start a new support session from the platform portal.',
        );
      redeemedHandoffs.set(payload.n, payload.exp);
      const maxAge = Math.max(0, Math.floor((payload.s.rtExp - now) / 1000));
      const headers = new Headers({
        'Content-Type': 'application/json',
        'Cache-Control': 'no-store',
      });
      for (const c of setCookies) headers.append('Set-Cookie', c);
      headers.append(
        'Set-Cookie',
        `${sessionCookie}=${await seal(payload.s)}; ${attrs}; HttpOnly; Max-Age=${maxAge}`,
      );
      return new Response(JSON.stringify({ tenantId: payload.tenantId }), { status: 200, headers });
    }
    if (!csrf) {
      csrf = b64url(crypto.getRandomValues(new Uint8Array(24)));
      setCookies.push(`${csrfCookie}=${csrf}; ${attrs}`);
    }

    // Client IP for the API's rate limits. Only the rightmost X-Forwarded-For entry is trusted: it is
    // the one written by the proxy in front of this app. Earlier entries come from the browser and can
    // be forged (Next.js keeps a client-sent header as is). Production must sit behind such a proxy.
    const forwardFor =
      request.headers.get('x-forwarded-for')?.split(',').pop()?.trim() ||
      request.headers.get('x-real-ip') ||
      null;
    let session = await unseal(cookies.get(sessionCookie));
    const hadSession = !!cookies.get(sessionCookie);
    let sessionChanged = false;
    let sessionCleared = hadSession && !session;

    if (session && session.atExp - Date.now() < REFRESH_EARLY_MS) {
      const next = await refresh(session, forwardFor);
      if (next) {
        session = next;
        sessionChanged = true;
      } else {
        session = null;
        sessionCleared = true;
      }
    }

    // Buffered so the request can be replayed once after a refresh (imports are a few MB at most).
    const body =
      request.method === 'GET' || request.method === 'HEAD'
        ? undefined
        : await request.arrayBuffer();

    const send = (s: SessionTokens | null) => {
      const headers = new Headers();
      for (const h of FORWARD_REQUEST_HEADERS) {
        const v = request.headers.get(h);
        if (v) headers.set(h, v);
      }
      if (forwardFor) headers.set('X-Forwarded-For', forwardFor);
      if (s) headers.set('Authorization', `Bearer ${s.at}`);
      return fetch(`${api}${rest}${url.search}`, {
        method: request.method,
        headers,
        body,
        redirect: 'manual',
      });
    };

    let upstream: Response;
    try {
      upstream = await send(session);
      if (upstream.status === 401 && session) {
        const code = await upstream
          .clone()
          .json()
          .then((p: { code?: string }) => p.code)
          .catch(() => undefined);
        if (code === 'TOKEN_EXPIRED') {
          const next = await refresh(session, forwardFor);
          if (next) {
            session = next;
            sessionChanged = true;
            upstream = await send(session);
          }
        }
        if (upstream.status === 401) {
          session = null;
          sessionCleared = true;
        }
      }
    } catch {
      return problem(502, 'SERVICE_UNAVAILABLE', 'The HomeBell service is unreachable.');
    }

    const headers = new Headers();
    upstream.headers.forEach((v, k) => {
      if (!DROP_RESPONSE_HEADERS.has(k.toLowerCase())) headers.set(k, v);
    });

    let outBody: BodyInit | null = upstream.body;
    const isJson = (upstream.headers.get('content-type') ?? '').includes('json');
    const mayCarryTokens =
      rest.startsWith('/v1/auth/') || rest.startsWith('/v1/platform/support-sessions');
    if (upstream.ok && isJson && mayCarryTokens) {
      const json = (await upstream.json().catch(() => null)) as Record<string, unknown> | null;
      if (json && isTokenPair(json.tokens)) {
        if (rest.startsWith('/v1/auth/')) {
          session = fromWire(json.tokens);
          sessionChanged = true;
          sessionCleared = false;
        }
        if (
          options.app === 'platform' &&
          rest === '/v1/platform/support-sessions' &&
          request.method === 'POST' &&
          typeof json.tenantId === 'string'
        ) {
          // Not in the contract: added by the BFF for the school app (ADR-0016 support hand-off).
          const expiresAt = Date.parse(String(json.expiresAt));
          const code = await sealHandoff({
            s: fromWire(json.tokens),
            tenantId: json.tenantId,
            exp: Math.min(Date.now() + HANDOFF_TTL_MS, Number.isFinite(expiresAt) ? expiresAt : 0),
            n: b64url(crypto.getRandomValues(new Uint8Array(16))),
          });
          if (code) json.handoffCode = code;
        }
        json.tokens = { ...json.tokens, accessToken: '', refreshToken: '' };
      } else if (json && rest === '/v1/auth/refresh' && isTokenPair(json)) {
        // The browser never calls refresh itself; if it does, keep the tokens here.
        session = fromWire(json);
        sessionChanged = true;
        Object.assign(json, { accessToken: '', refreshToken: '' });
      }
      outBody = json === null ? null : JSON.stringify(json);
    }

    if (rest === '/v1/auth/logout' && request.method === 'POST') {
      session = null;
      sessionCleared = hadSession || sessionChanged;
      sessionChanged = false;
    }

    if (session && sessionChanged) {
      const maxAge = Math.max(0, Math.floor((session.rtExp - Date.now()) / 1000));
      setCookies.push(
        `${sessionCookie}=${await seal(session)}; ${attrs}; HttpOnly; Max-Age=${maxAge}`,
      );
    } else if (sessionCleared) {
      setCookies.push(`${sessionCookie}=; ${attrs}; HttpOnly; Max-Age=0`);
    }
    for (const c of setCookies) headers.append('Set-Cookie', c);
    headers.set('Cache-Control', 'no-store');

    const status = upstream.status;
    return new Response(status === 204 || status === 304 ? null : outBody, {
      status,
      statusText: upstream.statusText,
      headers,
    });
  };
}
