import {
  HttpTransportType,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type HubConnection,
} from '@microsoft/signalr';
import type {
  JoinTenantQueueArgs,
  JoinTenantQueueResult,
  RealtimeEvent,
} from '@homebell/contracts';
import type {
  ConnectionState,
  DisplayFeedChannel,
  DisplayFeedEvent,
  GuardianFeed,
  GuardianFeedEvent,
  QueueFeed,
  QueueFeedEvent,
  Subscription,
} from './realtime';

/** Where to connect and with which `access_token` (a fresh value on every (re)connect). */
export interface HubEndpoint {
  url: string;
  accessToken: string;
}

// This package compiles without DOM or Node types; both browsers and React Native provide these timers.
declare function setTimeout(callback: () => void, ms: number): unknown;
declare function clearTimeout(handle: unknown): void;

const RETRY_MS = [0, 2_000, 5_000, 10_000, 20_000, 30_000];

/**
 * SignalR feed (realtime.asyncapi.yaml): every server event arrives through the client method `event`.
 * WebSockets only, without the negotiate round trip, so the browser needs no CORS and staff tickets
 * (single-use) are consumed exactly once per connection. Reconnects forever with back-off and asks for a
 * new endpoint each time; consumers catch up over HTTP when the state returns to `connected`.
 */
abstract class SignalRFeedBase<E extends RealtimeEvent> {
  private _state: ConnectionState = 'idle';
  private readonly listeners = new Set<(e: E) => void>();
  private readonly stateListeners = new Set<(s: ConnectionState) => void>();
  protected connection: HubConnection | null = null;
  private stopped = false;
  private endpoint: HubEndpoint | null = null;
  private starting: Promise<void> | null = null;
  private retryTimer: unknown = null;
  private startFailures = 0;

  constructor(private readonly resolve: () => Promise<HubEndpoint>) {}

  get state(): ConnectionState {
    return this._state;
  }

  private setState(s: ConnectionState): void {
    if (this._state === s) return;
    this._state = s;
    for (const l of this.stateListeners) l(s);
  }

  /** Re-applies hub subscriptions (joins) after a reconnect. */
  protected async afterReconnect(): Promise<void> {}

  /**
   * Starts the connection. If the first start fails (API down, no network), it is retried with the same
   * back-off until it succeeds or `disconnect()` is called; the returned promise still rejects so the
   * caller can fall back (for example to HTTP polling) meanwhile.
   */
  connect(): Promise<void> {
    if (this.connection) return Promise.resolve();
    this.stopped = false;
    if (this.retryTimer) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
    this.starting ??= this.start().finally(() => {
      this.starting = null;
    });
    return this.starting;
  }

  private scheduleRetry(): void {
    if (this.stopped || this.retryTimer) return;
    const delay = RETRY_MS[Math.min(++this.startFailures, RETRY_MS.length - 1)]!;
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      if (!this.stopped && !this.connection) this.connect().catch(() => undefined);
    }, delay);
  }

  private async start(): Promise<void> {
    this.setState(
      this._state === 'idle' || this._state === 'disconnected' ? 'connecting' : 'reconnecting',
    );
    try {
      this.endpoint = await this.resolve();
    } catch (e) {
      if (this.stopped) return this.setState('disconnected');
      this.setState('reconnecting');
      this.scheduleRetry();
      throw e;
    }
    // disconnect() ran while the endpoint (a single-use ticket) was being fetched: do not open a socket.
    if (this.stopped) return this.setState('disconnected');
    let first = true;
    const connection = new HubConnectionBuilder()
      .withUrl(this.endpoint.url, {
        transport: HttpTransportType.WebSockets,
        skipNegotiation: true,
        // The first connect uses the endpoint resolved above; every reconnect gets a fresh one.
        accessTokenFactory: async () => {
          if (first) {
            first = false;
            return this.endpoint!.accessToken;
          }
          this.endpoint = await this.resolve();
          return this.endpoint.accessToken;
        },
      })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: (ctx) =>
          this.stopped ? null : RETRY_MS[Math.min(ctx.previousRetryCount, RETRY_MS.length - 1)]!,
      })
      .configureLogging(LogLevel.Warning)
      .build();
    connection.on('event', (e: E) => {
      for (const l of this.listeners) l(e);
    });
    connection.onreconnecting(() => this.setState('reconnecting'));
    connection.onreconnected(async () => {
      try {
        await this.afterReconnect();
        this.setState('connected');
      } catch {
        this.setState('reconnecting');
      }
    });
    connection.onclose(() => {
      if (this.connection !== connection) return;
      this.connection = null;
      this.setState('disconnected');
    });
    this.connection = connection;
    try {
      await connection.start();
      if (this.stopped) {
        // disconnect() ran during start(); close the socket that was just opened.
        if (this.connection === connection) this.connection = null;
        await connection.stop();
        return this.setState('disconnected');
      }
      this.startFailures = 0;
      this.setState('connected');
    } catch (e) {
      if (this.connection === connection) this.connection = null;
      if (this.stopped) return this.setState('disconnected');
      this.setState('reconnecting');
      this.scheduleRetry();
      throw e;
    }
  }

  async disconnect(): Promise<void> {
    this.stopped = true;
    if (this.retryTimer) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
    const c = this.connection;
    this.connection = null;
    if (c && c.state !== HubConnectionState.Disconnected) await c.stop();
    this.setState('disconnected');
  }

  onEvent(listener: (event: E) => void): Subscription {
    this.listeners.add(listener);
    return { unsubscribe: () => this.listeners.delete(listener) };
  }

  onStateChange(listener: (state: ConnectionState) => void): Subscription {
    this.stateListeners.add(listener);
    return { unsubscribe: () => this.stateListeners.delete(listener) };
  }

  protected invoke<T>(method: string, ...args: unknown[]): Promise<T> {
    if (!this.connection) return Promise.reject(new Error('Realtime is not connected'));
    return this.connection.invoke<T>(method, ...args);
  }
}

/** Staff live queue (/hubs/queue). `resolve` asks the API (via the BFF) for a realtime ticket. */
export class SignalRQueueFeed extends SignalRFeedBase<QueueFeedEvent> implements QueueFeed {
  private joined: JoinTenantQueueArgs | null = null;

  async join(args: JoinTenantQueueArgs): Promise<JoinTenantQueueResult> {
    this.joined = args;
    return this.invoke<JoinTenantQueueResult>('JoinTenantQueue', args);
  }

  async subscribeClasses(tenantId: string, classIds: readonly string[]): Promise<void> {
    await this.invoke('SubscribeClasses', { tenantId, classIds });
  }

  protected override async afterReconnect(): Promise<void> {
    if (this.joined) await this.invoke('JoinTenantQueue', { tenantId: this.joined.tenantId });
  }
}

/** TV board (/hubs/display), authenticated with the display token. */
export class SignalRDisplayFeed
  extends SignalRFeedBase<DisplayFeedEvent>
  implements DisplayFeedChannel
{
  async hello(lastSeq: number | null): Promise<JoinTenantQueueResult> {
    return this.invoke<JoinTenantQueueResult>('Hello', { lastSeq, appVersion: '1.0.0' });
  }
}

/** Guardian app (/hubs/guardian), authenticated with the guardian access token. */
export class SignalRGuardianFeed
  extends SignalRFeedBase<GuardianFeedEvent>
  implements GuardianFeed {}
