import type { PickupRequestState } from '@homebell/contracts';
import { t } from '@homebell/copy';

/** The status line for a pickup request in the chosen language (the server's `statusMessage` is English). */
export const statusText = (state: PickupRequestState, name: string): string =>
  t(`app.status.${state}`, { name });
