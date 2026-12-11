import type { PushPermission } from '@homebell/client-services';
import { API_MODE } from '@/platform/api-mode';
import { listenerBus, type AppPushService } from '@/platform/push-bus';

export type { AppPushService } from '@/platform/push-bus';

/**
 * Push notifications. Two parts:
 * - In-app banners: the session feeds them from the realtime feed while the app is open (`emit`).
 * - System notifications (real mode): the device token (FCM on Android, APNs on iOS) is registered with
 *   the API, which sends a push while the app is closed. Tapping one reaches `onPush` with `opened: true`.
 * Mock mode keeps a stand-in that pretends permission and a token exist.
 */

export function createMockPush(): AppPushService {
  const bus = listenerBus();
  let permission: PushPermission = 'undetermined';
  return {
    getPermission: async () => permission,
    requestPermission: async () => (permission = 'granted'),
    getToken: async () =>
      permission === 'granted' ? { provider: 'fcm', token: 'mock-fcm-token' } : null,
    onTokenRefresh: () => ({ unsubscribe() {} }),
    onPush: bus.add,
    emit: bus.emit,
  };
}

export const pushService: AppPushService =
  API_MODE === 'real'
    ? // Loaded only when needed: expo-notifications is slow to load and unused in mock mode.
      // eslint-disable-next-line @typescript-eslint/no-require-imports
      (
        require('@/platform/push-native') as typeof import('@/platform/push-native')
      ).createNativePush()
    : createMockPush();
