/** keepPushRegistered: the token goes to the API at launch, on every return to the foreground and on refresh. */
import type { PushPermission, PushToken } from '@homebell/client-services';
import { keepPushRegistered, type AppStateLike } from '@/platform/push-registration';

const flush = () => new Promise((r) => setTimeout(r, 0));

function setup(permission: PushPermission = 'granted') {
  const state = { permission, token: { provider: 'apns', token: 'apns-1' } as PushToken | null };
  let refresh: ((t: PushToken) => void) | null = null;
  const appListeners = new Set<(s: string) => void>();
  const push = {
    getPermission: jest.fn(async () => state.permission),
    getToken: jest.fn(async () => state.token),
    onTokenRefresh: jest.fn((l: (t: PushToken) => void) => {
      refresh = l;
      return { unsubscribe: jest.fn(() => void (refresh = null)) };
    }),
  };
  const appState: AppStateLike = {
    addEventListener: (_type, l) => {
      appListeners.add(l);
      return { remove: () => void appListeners.delete(l) };
    },
  };
  const sent: PushToken[] = [];
  const keep = keepPushRegistered(push, appState, (t) => sent.push(t));
  return {
    state,
    sent,
    keep,
    appListeners,
    toForeground: async (s = 'active') => {
      appListeners.forEach((l) => l(s));
      await flush();
    },
    refresh: (t: PushToken) => refresh?.(t),
  };
}

describe('keepPushRegistered', () => {
  it('sends the token at launch and again each time the app is back in the foreground', async () => {
    const s = setup();
    await flush();
    expect(s.sent).toEqual([{ provider: 'apns', token: 'apns-1' }]);

    await s.toForeground('background');
    expect(s.sent).toHaveLength(1);

    s.state.token = { provider: 'apns', token: 'apns-2' };
    await s.toForeground();
    expect(s.sent).toEqual([
      { provider: 'apns', token: 'apns-1' },
      { provider: 'apns', token: 'apns-2' },
    ]);
  });

  it('sends nothing until notifications are allowed, then on the next return to the foreground', async () => {
    const s = setup('undetermined');
    await flush();
    expect(s.sent).toEqual([]);

    s.state.permission = 'granted'; // allowed in the phone's settings meanwhile
    await s.toForeground();
    expect(s.sent).toEqual([{ provider: 'apns', token: 'apns-1' }]);
  });

  it('sends a refreshed token and stops after sign-out', async () => {
    const s = setup();
    await flush();
    s.refresh({ provider: 'fcm', token: 'fcm-2' });
    expect(s.sent).toContainEqual({ provider: 'fcm', token: 'fcm-2' });

    s.keep.stop();
    expect(s.appListeners.size).toBe(0);
    s.refresh({ provider: 'fcm', token: 'fcm-3' });
    await s.toForeground();
    expect(s.sent).not.toContainEqual({ provider: 'fcm', token: 'fcm-3' });
    expect(s.sent).toHaveLength(2);
  });

  it('a launch send still in flight at sign-out is dropped', async () => {
    const s = setup();
    s.keep.stop(); // before getPermission/getToken resolve
    await flush();
    expect(s.sent).toEqual([]);
  });
});
