import { useEffect } from 'react';
import { pickLanguage } from '@homebell/copy';
import { useServices, useSession } from '@/services/session';
import { chooseLanguage, chosenLanguage } from './language';

/**
 * Keeps this phone and the server on the same language, so notifications match the app: a choice made on this
 * phone is saved on the server; with none, the server's choice (made on an earlier phone) is used here.
 */
export function LanguageSync() {
  const { status, me, limited } = useSession();
  const { client } = useServices();
  const userId = me?.userId;
  const server = me?.preferredLocale ?? null;
  useEffect(() => {
    if (status !== 'signedIn' || !userId || limited) return;
    void (async () => {
      const local = await chosenLanguage();
      if (local && local !== server)
        await client.PATCH('/v1/me/profile', { body: { locale: local } }).catch(() => undefined);
      else if (!local && server) await chooseLanguage(pickLanguage([server]));
    })();
  }, [status, userId, server, limited, client]);
  return null;
}
