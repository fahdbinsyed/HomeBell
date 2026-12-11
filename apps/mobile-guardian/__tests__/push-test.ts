/** Real-mode push service over a stand-in expo-notifications (no native code in Jest). */
import * as Notifications from 'expo-notifications';
import { createMockPush } from '@/platform/push';
import { createNativePush, PUSH_CHANNEL } from '@/platform/push-native';

jest.mock('expo-notifications', () => {
  const responseListeners: ((r: unknown) => void)[] = [];
  const tokenListeners: ((t: unknown) => void)[] = [];
  return {
    DEFAULT_ACTION_IDENTIFIER: 'expo.modules.notifications.actions.DEFAULT',
    AndroidImportance: { HIGH: 6 },
    setNotificationHandler: jest.fn(),
    setNotificationChannelAsync: jest.fn(async () => null),
    getPermissionsAsync: jest.fn(async () => ({ status: 'undetermined' })),
    requestPermissionsAsync: jest.fn(async () => ({ status: 'granted' })),
    getDevicePushTokenAsync: jest.fn(async () => ({ type: 'android', data: 'fcm-token-1' })),
    addPushTokenListener: jest.fn((l: (t: unknown) => void) => {
      tokenListeners.push(l);
      return { remove: jest.fn() };
    }),
    addNotificationResponseReceivedListener: jest.fn((l: (r: unknown) => void) => {
      responseListeners.push(l);
      return { remove: jest.fn() };
    }),
    getLastNotificationResponseAsync: jest.fn(async () => null),
    clearLastNotificationResponseAsync: jest.fn(async () => undefined),
    __fireResponse: (r: unknown) => responseListeners.forEach((l) => l(r)),
    __fireToken: (t: unknown) => tokenListeners.forEach((l) => l(t)),
  };
});

const N = Notifications as jest.Mocked<typeof Notifications> & {
  __fireResponse(r: unknown): void;
  __fireToken(t: unknown): void;
};

const tap = (id: string, data: Record<string, unknown>) => ({
  actionIdentifier: N.DEFAULT_ACTION_IDENTIFIER,
  notification: { request: { identifier: id, content: { title: 'Leo', body: 'Ready', data } } },
});

beforeEach(() => jest.clearAllMocks());

describe('native push service', () => {
  it('registers an FCM token on Android and an APNs token on iOS', async () => {
    expect(await createNativePush({ remote: true, os: 'android' }).getToken()).toEqual({
      provider: 'fcm',
      token: 'fcm-token-1',
    });
    N.getDevicePushTokenAsync.mockResolvedValueOnce({ type: 'ios', data: 'apns-hex' });
    expect(await createNativePush({ remote: true, os: 'ios' }).getToken()).toEqual({
      provider: 'apns',
      token: 'apns-hex',
    });
  });

  it('gives no token in Expo Go, or when the OS call fails', async () => {
    expect(await createNativePush({ remote: false, os: 'android' }).getToken()).toBeNull();
    expect(N.getDevicePushTokenAsync).not.toHaveBeenCalled();
    N.getDevicePushTokenAsync.mockRejectedValueOnce(new Error('FirebaseApp is not initialized'));
    expect(await createNativePush({ remote: true, os: 'android' }).getToken()).toBeNull();
  });

  it('creates the Android channel before asking for permission', async () => {
    const order: string[] = [];
    N.setNotificationChannelAsync.mockImplementationOnce(async () => {
      order.push('channel');
      return null;
    });
    N.requestPermissionsAsync.mockImplementationOnce(async () => {
      order.push('ask');
      return { status: 'granted' } as never;
    });
    expect(await createNativePush({ remote: true, os: 'android' }).requestPermission()).toBe(
      'granted',
    );
    expect(order).toEqual(['channel', 'ask']);
    expect(N.setNotificationChannelAsync).toHaveBeenCalledWith(
      PUSH_CHANNEL,
      expect.objectContaining({ importance: 6 }),
    );
  });

  it('asks again until the user has refused for good', async () => {
    const push = createNativePush({ remote: true, os: 'android' });
    N.getPermissionsAsync.mockResolvedValueOnce({ status: 'denied', canAskAgain: true } as never);
    expect(await push.getPermission()).toBe('undetermined');
    N.getPermissionsAsync.mockResolvedValueOnce({ status: 'denied', canAskAgain: false } as never);
    expect(await push.getPermission()).toBe('denied');
  });

  it('does not show a system notification while the app is open', async () => {
    createNativePush({ remote: true, os: 'android' });
    const handler = N.setNotificationHandler.mock.calls[0]![0]!;
    const behavior = await handler.handleNotification({} as never);
    expect(behavior).toMatchObject({ shouldShowBanner: false, shouldShowList: false });
  });

  it('passes a refreshed token on', () => {
    const got: unknown[] = [];
    createNativePush({ remote: true, os: 'ios' }).onTokenRefresh((t) => got.push(t));
    N.__fireToken({ type: 'ios', data: 'apns-2' });
    expect(got).toEqual([{ provider: 'apns', token: 'apns-2' }]);
  });

  it('survives a build that refuses token listeners (Expo Go on Android throws)', () => {
    N.addPushTokenListener.mockImplementationOnce(() => {
      throw new Error('removed from Expo Go');
    });
    const sub = createNativePush({ remote: true, os: 'android' }).onTokenRefresh(() => undefined);
    expect(() => sub.unsubscribe()).not.toThrow();
  });

  it('hands a tap on, once, with its type and pickup id', async () => {
    const launch = tap('n1', { type: 'pickup_status', pickupRequestId: 'r1' });
    N.getLastNotificationResponseAsync.mockResolvedValueOnce(launch as never);
    const push = createNativePush({ remote: true, os: 'android' });
    const got: unknown[] = [];
    push.onPush((p) => got.push(p));
    N.__fireResponse(launch); // the same tap also reaches the listener
    await new Promise((r) => setTimeout(r, 0));
    expect(got).toEqual([
      {
        type: 'pickup_status',
        title: 'Leo',
        body: 'Ready',
        data: { type: 'pickup_status', pickupRequestId: 'r1' },
        opened: true,
      },
    ]);
    N.__fireResponse(tap('n2', { type: 'something_new' }));
    expect(got[1]).toMatchObject({ type: 'system', opened: true });
  });
});

describe('mock push service', () => {
  it('pretends a token once permission is granted', async () => {
    const push = createMockPush();
    expect(await push.getToken()).toBeNull();
    await push.requestPermission();
    expect(await push.getToken()).toEqual({ provider: 'fcm', token: 'mock-fcm-token' });
  });
});
