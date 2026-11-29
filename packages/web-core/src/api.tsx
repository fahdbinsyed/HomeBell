'use client';
import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ApiError, createHomeBellClient, unwrap, type HomeBellClient } from '@homebell/api-client';
import type { MockEnvironment, MockApp } from '@homebell/mocks';
import type { DisplayFeedChannel, QueueFeed } from '@homebell/client-services';
import { SignalRDisplayFeed, SignalRQueueFeed } from '@homebell/client-services/signalr';
import { errorMessage } from '@homebell/copy';
import { DevPanel, ToastProvider } from '@homebell/ui-web';

export type ApiMode = 'mock' | 'real';

export interface ApiContextValue {
  mode: ApiMode;
  client: HomeBellClient;
  mock: MockEnvironment | null;
  createQueueFeed: () => QueueFeed;
  /** TV board realtime; `token` returns the current display token. */
  createDisplayFeed: (token: () => string | null) => DisplayFeedChannel;
}

const ApiContext = createContext<ApiContextValue | null>(null);

export function useApi(): ApiContextValue {
  const v = useContext(ApiContext);
  if (!v) throw new Error('useApi must be used inside <ApiProvider>');
  return v;
}

const readCookie = (name: string): string | null => {
  for (const part of document.cookie.split(';')) {
    const [k, ...v] = part.trim().split('=');
    if (k === name) return decodeURIComponent(v.join('='));
  }
  return null;
};

export function ApiProvider({
  app,
  mode,
  children,
  onUnauthorized,
  apiBaseUrl = 'http://localhost:5080',
}: {
  app: MockApp;
  mode: ApiMode;
  /** API origin for apps without a BFF (the TV display calls it directly with its display token). */
  apiBaseUrl?: string;
  children: ReactNode;
  onUnauthorized?: () => void;
}) {
  const [value, setValue] = useState<ApiContextValue | null>(null);
  const queryClient = useMemo(
    () =>
      new QueryClient({
        defaultOptions: {
          queries: {
            staleTime: 15_000,
            refetchOnWindowFocus: false,
            retry: (count, err) =>
              !(err instanceof ApiError && err.status >= 400 && err.status < 500) && count < 2,
          },
          mutations: { retry: false },
        },
      }),
    [],
  );

  useEffect(() => {
    let cancelled = false;
    (async () => {
      if (mode === 'mock') {
        // Loaded lazily so real builds can tree-shake the mock layer.
        const { createBrowserMockEnvironment } = await import('@homebell/mocks/browser');
        const simulator =
          app === 'school'
            ? { createRequests: true, autoAcknowledge: true }
            : app === 'display'
              ? { createRequests: true, autoDispatch: true, autoAcknowledge: true }
              : false;
        const env = createBrowserMockEnvironment({ app, simulator });
        const client = createHomeBellClient({
          baseUrl: 'https://api.homebell.mock',
          fetch: env.fetch,
          onUnauthorized: () => onUnauthorized?.(),
        });
        if (!cancelled)
          setValue({
            mode,
            client,
            mock: env,
            createQueueFeed: () => env.createQueueFeed(),
            createDisplayFeed: (token) => env.createDisplayFeed(token),
          });
      } else if (app === 'display') {
        // No BFF: the display token travels as a bearer header (CORS on /v1/display/* only).
        const client = createHomeBellClient({
          baseUrl: apiBaseUrl,
          onUnauthorized: () => onUnauthorized?.(),
        });
        const unavailable = (): QueueFeed => {
          throw new Error('The display app has no staff queue feed');
        };
        if (!cancelled)
          setValue({
            mode,
            client,
            mock: null,
            createQueueFeed: unavailable,
            createDisplayFeed: (token) =>
              new SignalRDisplayFeed(async () => ({
                url: `${apiBaseUrl.replace(/\/$/, '')}/hubs/display`,
                accessToken: token() ?? '',
              })),
          });
      } else {
        const csrfName = `__Host-hb_${app}_csrf`;
        const client = createHomeBellClient({
          baseUrl: '/api/hb',
          getCsrfToken: async () => {
            if (!readCookie(csrfName))
              await fetch('/api/hb/csrf', { credentials: 'same-origin' }).catch(() => undefined);
            return readCookie(csrfName);
          },
          onUnauthorized: () => onUnauthorized?.(),
        });
        // Staff realtime: a single-use ticket from the API (through the BFF) opens the hub directly.
        const createQueueFeed = () =>
          new SignalRQueueFeed(async () => {
            const t = await unwrap(
              client.POST('/v1/auth/realtime-tickets', { body: { hub: 'queue' } }),
            );
            return { url: t.hubUrl, accessToken: t.ticket };
          });
        if (!cancelled)
          setValue({
            mode,
            client,
            mock: null,
            createQueueFeed,
            createDisplayFeed: () => {
              throw new Error('Only the display app has a display feed');
            },
          });
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [app, mode, onUnauthorized, apiBaseUrl]);

  useEffect(() => () => value?.mock?.stop(), [value]);

  if (!value) return null;
  return (
    <ApiContext.Provider value={value}>
      <QueryClientProvider client={queryClient}>
        <ToastProvider>
          {children}
          {value.mock && <MockPanel env={value.mock} onChange={() => queryClient.clear()} />}
        </ToastProvider>
      </QueryClientProvider>
    </ApiContext.Provider>
  );
}

function MockPanel({ env, onChange }: { env: MockEnvironment; onChange: () => void }) {
  const [current, setCurrent] = useState(env.currentScenario().id);
  return (
    <DevPanel
      scenarios={env.scenarios}
      current={current}
      onSelect={(id) => {
        env.setScenario(id);
        setCurrent(id);
        onChange();
        window.location.reload();
      }}
      onReset={() => {
        env.reset();
        onChange();
        window.location.reload();
      }}
    />
  );
}

/** Human message for any error thrown by the API client. */
export const messageFor = (err: unknown): string =>
  err instanceof ApiError ? errorMessage(err.code) : errorMessage(null);

/** Field errors from a VALIDATION_FAILED problem, keyed by field path. */
export function fieldErrors(err: unknown): Record<string, string> {
  if (!(err instanceof ApiError) || !err.problem?.errors) return {};
  return Object.fromEntries(err.problem.errors.map((e) => [e.field, e.message]));
}

/** Problem `detail` is shown only alongside the mapped message (e.g. validation hints). */
export const detailFor = (err: unknown): string | null =>
  err instanceof ApiError ? (err.problem?.detail ?? null) : null;

export { ApiError };
