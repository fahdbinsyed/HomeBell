import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { router } from 'expo-router';
import { formatDate, formatDateTime, t } from '@homebell/copy';
import { keys, messageFor } from '@/services/api';
import { useServices } from '@/services/session';
import { useSignInMethod } from '@/features/sign-in-code';
import { Badge, Banner, Button, Card, ErrorView, LoadingView, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';

export default function DeviceScreen() {
  const { client } = useServices();
  const { method } = useSignInMethod();
  const q = useQuery({ queryKey: keys.device, queryFn: () => unwrap(client.GET('/v1/me/device')) });
  if (q.isPending) return <LoadingView />;
  if (q.error)
    return (
      <Screen header={<Header title={t('app.account.thisPhone')} />}>
        <ErrorView message={messageFor(q.error)} onRetry={() => q.refetch()} />
      </Screen>
    );
  const d = q.data;
  return (
    <Screen testID="device-screen" header={<Header title={t('app.account.thisPhone')} />}>
      <Card>
        <Text variant="heading">{d.currentDevice.model}</Text>
        <Text variant="muted">
          {t('app.device.activeSince', {
            platform:
              d.currentDevice.platform === 'ios'
                ? t('app.conflict.iphone')
                : t('app.conflict.android'),
            date: formatDate(d.currentDevice.activatedAt),
          })}
        </Text>
        <Badge
          tone={d.isActiveDevice ? 'success' : 'warning'}
          label={d.isActiveDevice ? t('app.device.activePhone') : t('app.device.notActivePhone')}
        />
      </Card>
      <Banner
        tone="info"
        message={
          d.nextTransferAllowedAt
            ? t('app.device.after', { date: formatDateTime(d.nextTransferAllowedAt) })
            : method === 'school_code'
              ? t('app.device.canMoveCode')
              : t('app.device.canMoveOtp')
        }
      />
      {method === 'school_code' && (
        <Button
          testID="open-move"
          title={t('app.device.moveButton')}
          onPress={() => router.push('/move')}
        />
      )}
      <Text variant="heading">{t('app.device.transfers')}</Text>
      {d.transferHistory.length === 0 ? (
        <Text variant="muted">{t('app.device.noTransfers')}</Text>
      ) : (
        d.transferHistory.map((x) => (
          <Card key={x.id}>
            <Text>
              {x.fromDevice?.model ?? t('app.device.previousPhone')} → {x.toDevice.model}
            </Text>
            <Text variant="small">
              {formatDateTime(x.at)}
              {x.viaOverride ? t('app.device.override') : ''}
            </Text>
          </Card>
        ))
      )}
    </Screen>
  );
}
