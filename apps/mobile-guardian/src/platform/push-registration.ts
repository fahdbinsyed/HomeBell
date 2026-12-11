import type { PushService, PushToken } from '@homebell/client-services';

/** The part of React Native's AppState this needs (a stand-in in tests). */
export type AppStateLike = {
  addEventListener(type: 'change', listener: (state: string) => void): { remove(): void };
};

/**
 * Keeps this phone's push token registered while signed in: sent now (app launch or sign-in), every time
 * the app comes back to the foreground, and whenever the OS replaces the token. Sent only once
 * notifications are allowed (the Alerts tab asks).
 *
 * The server may have dropped the token meanwhile (it deletes tokens the push service reports as bad,
 * and a phone belongs to the account that registered it last), and a phone can stay in memory for days
 * without a cold launch. The API keeps one token per user and install, so repeats are harmless.
 */
export function keepPushRegistered(
  push: Pick<PushService, 'getPermission' | 'getToken' | 'onTokenRefresh'>,
  appState: AppStateLike,
  register: (token: PushToken) => void,
): { stop(): void } {
  let live = true;
  const send = (token: PushToken) => {
    if (live) register(token);
  };
  const sendCurrent = () =>
    void (async () => {
      if ((await push.getPermission()) !== 'granted') return;
      const token = await push.getToken();
      if (token) send(token);
    })().catch(() => undefined);

  sendCurrent();
  const app = appState.addEventListener('change', (next) => {
    if (next === 'active') sendCurrent();
  });
  const refresh = push.onTokenRefresh(send);
  return {
    stop() {
      live = false;
      app.remove();
      refresh.unsubscribe();
    },
  };
}
