import { isRunningInExpoGo } from 'expo';
import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';
import type { IncomingPush, PushPermission, PushToken } from '@homebell/client-services';
import type { NotificationType } from '@homebell/contracts';
import { t } from '@homebell/copy';
import { listenerBus, type AppPushService } from '@/platform/push-bus';

/**
 * Real-mode push: the device token (FCM on Android, APNs on iOS) for the API, and taps on system
 * notifications. Loaded only in real mode, so mock mode never touches expo-notifications.
 */

/** Android channel; the same id as `defaultChannel` in app.json (the plugin only names it). */
export const PUSH_CHANNEL = 'pickup';

const KNOWN_TYPES: readonly NotificationType[] = [
  'pickup_status',
  'pickup_reminder',
  'access_changed',
  'invitation_redeemed',
  'device_transferred',
  'phone_approval_needed',
  'license_expiring',
  'tenant_notice',
  'system',
];

/** A tapped system notification, in the shape the banner and deep links use. */
export function toIncomingPush(n: Notifications.Notification): IncomingPush {
  const c = n.request.content;
  const data: Record<string, string> = {};
  for (const [k, v] of Object.entries(c.data ?? {}))
    if (v !== null && v !== undefined) data[k] = String(v);
  const type = KNOWN_TYPES.find((k) => k === data.type) ?? 'system';
  return { type, title: c.title ?? '', body: c.body ?? '', data, opened: true };
}

function toPushToken(t: Notifications.DevicePushToken): PushToken | null {
  if (t.type !== 'android' && t.type !== 'ios') return null;
  return { provider: t.type === 'ios' ? 'apns' : 'fcm', token: String(t.data) };
}

export function createNativePush(
  opts: { remote?: boolean; os?: typeof Platform.OS } = {},
): AppPushService {
  const os = opts.os ?? Platform.OS;
  // Expo Go cannot receive remote pushes (Android since SDK 53), and on iOS its token belongs to Expo Go.
  const remote = opts.remote ?? !isRunningInExpoGo();
  const bus = listenerBus();
  let channel: Promise<unknown> | null = null;
  let launchChecked = false;
  // A tap can arrive both from the listener and as the launch response: handle each notification once.
  const handled = new Set<string>();
  const tapped = (r: Notifications.NotificationResponse | null) => {
    if (!r || r.actionIdentifier !== Notifications.DEFAULT_ACTION_IDENTIFIER) return null;
    const id = r.notification.request.identifier;
    if (handled.has(id)) return null;
    handled.add(id);
    return toIncomingPush(r.notification);
  };

  // In the foreground the realtime feed already shows an in-app banner: don't show the system one too.
  Notifications.setNotificationHandler({
    handleNotification: async () => ({
      shouldShowBanner: false,
      shouldShowList: false,
      shouldPlaySound: false,
      shouldSetBadge: false,
    }),
  });
  Notifications.addNotificationResponseReceivedListener((r) => {
    const p = tapped(r);
    if (p) bus.emit(p);
  });

  // Our own channel: high importance (heads-up alerts) and a name in the user's language.
  const ensureChannel = () =>
    os !== 'android'
      ? Promise.resolve()
      : (channel ??= Notifications.setNotificationChannelAsync(PUSH_CHANNEL, {
          name: t('app.push.channelName'),
          importance: Notifications.AndroidImportance.HIGH,
        }).catch((e: unknown) => {
          if (__DEV__) console.warn('[push] could not create the notification channel', e);
          channel = null;
        }));

  // Android can say "denied" before the first prompt; only a refusal that can't be asked again counts.
  const status = (s: { status: string; canAskAgain?: boolean }): PushPermission =>
    s.status === 'granted'
      ? 'granted'
      : s.status === 'denied' && s.canAskAgain === false
        ? 'denied'
        : 'undetermined';

  return {
    getPermission: async () => status(await Notifications.getPermissionsAsync()),
    requestPermission: async () => {
      await ensureChannel();
      return status(await Notifications.requestPermissionsAsync());
    },
    getToken: async () => {
      if (!remote) return null;
      try {
        await ensureChannel();
        return toPushToken(await Notifications.getDevicePushTokenAsync());
      } catch {
        return null; // e.g. Android build without Firebase config
      }
    },
    onTokenRefresh(listener) {
      if (!remote) return { unsubscribe() {} };
      try {
        const sub = Notifications.addPushTokenListener((tok) => {
          const p = toPushToken(tok);
          if (p) listener(p);
        });
        return { unsubscribe: () => sub.remove() };
      } catch {
        return { unsubscribe() {} }; // no remote push in this build
      }
    },
    onPush(listener) {
      const sub = bus.add(listener);
      // A tap that started the app arrives before anyone listens: hand it to the first listener.
      if (!launchChecked) {
        launchChecked = true;
        void Notifications.getLastNotificationResponseAsync()
          .then((r) => {
            const p = tapped(r);
            if (p) listener(p);
            if (r) return Notifications.clearLastNotificationResponseAsync();
          })
          .catch(() => undefined);
      }
      return sub;
    },
    emit: bus.emit,
  };
}
