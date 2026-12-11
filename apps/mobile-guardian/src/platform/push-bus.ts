import type { IncomingPush, PushService } from '@homebell/client-services';

/** The push service the app uses: the shared interface plus `emit` for in-app banners. */
export type AppPushService = PushService & { emit(p: IncomingPush): void };

/** Listeners for incoming pushes (banners and taps). */
export function listenerBus() {
  const listeners = new Set<(p: IncomingPush) => void>();
  return {
    add(listener: (p: IncomingPush) => void) {
      listeners.add(listener);
      return { unsubscribe: () => void listeners.delete(listener) };
    },
    emit: (p: IncomingPush) => listeners.forEach((l) => l(p)),
  };
}
