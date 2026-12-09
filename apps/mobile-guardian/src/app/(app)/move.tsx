import { useEffect, useState } from 'react';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatDateTime, t } from '@homebell/copy';
import { codeOf, messageFor, metaOf } from '@/services/api';
import { useServices } from '@/services/session';
import { Banner, Button, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { QrCode } from '@/ui/qr-code';

const LIFE = 10 * 60_000; // as on the server; counted from when it arrived, so a wrong clock does not matter

/** The old phone shows a QR; the new phone scans it with its camera (ADR-0021). */
export default function MoveScreen() {
  const { client } = useServices();
  // The secret lives only here, while the screen is open.
  const [code, setCode] = useState<{ url: string; ends: number } | null>(null);
  const [now, setNow] = useState(() => Date.now());
  const create = useMutation({
    mutationFn: async () => {
      const r = await unwrap(client.POST('/v1/me/device-move-codes'));
      setNow(Date.now());
      setCode({ url: r.url, ends: Date.now() + LIFE });
    },
    gcTime: 0,
  });
  useEffect(() => {
    if (!code) return;
    const h = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(h);
  }, [code]);
  const left = code ? Math.ceil((code.ends - now) / 60_000) : 0;
  const until = metaOf(create.error).cooldownEndsAt;
  return (
    <Screen testID="move-screen" header={<Header title={t('app.device.moveButton')} />}>
      {create.error && (
        <Banner
          tone="warning"
          message={
            codeOf(create.error) === 'DEVICE_TRANSFER_COOLDOWN' && until
              ? t('app.move.from', { date: formatDateTime(String(until)) })
              : messageFor(create.error)
          }
        />
      )}
      {code && left > 0 ? (
        <>
          <Text style={{ fontSize: 17, lineHeight: 24 }}>{t('app.move.instructions')}</Text>
          <QrCode value={code.url} label={t('app.move.qrLabel')} />
          <Text style={{ textAlign: 'center' }}>
            {t('time.minutesLeft', { count: left })}. {t('app.move.ownPhoneOnly')}
          </Text>
        </>
      ) : (
        <>
          {code && <Banner tone="info" message={t('app.move.ended')} />}
          <Text style={{ fontSize: 17, lineHeight: 24 }}>{t('app.move.onePhone')}</Text>
          <Button
            testID="show-move-code"
            title={t('app.move.show')}
            loading={create.isPending}
            onPress={() => create.mutate()}
          />
        </>
      )}
    </Screen>
  );
}
