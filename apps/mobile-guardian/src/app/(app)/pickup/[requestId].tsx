import { useLocalSearchParams } from 'expo-router';
import { Alert, View } from 'react-native';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatTime, labels, t } from '@homebell/copy';
import { keys, messageFor, useIdempotencyKey } from '@/services/api';
import { useServices } from '@/services/session';
import { statusText } from '@/features/status';
import { Banner, Button, Card, ErrorView, LoadingView, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { Icon } from '@/ui/icons';
import { useTheme } from '@/ui/theme';

export default function PickupStatusScreen() {
  const { requestId } = useLocalSearchParams<{ requestId: string }>();
  const { client } = useServices();
  const { c } = useTheme();
  const qc = useQueryClient();
  const idem = useIdempotencyKey();
  const req = useQuery({
    queryKey: keys.pickup(requestId!),
    queryFn: () =>
      unwrap(
        client.GET('/v1/me/pickup-requests/{requestId}', {
          params: { path: { requestId: requestId! } },
        }),
      ),
    refetchInterval: 15_000,
  });
  const children = useQuery({
    queryKey: keys.children,
    queryFn: () => unwrap(client.GET('/v1/me/children')),
  });
  const refresh = () => void qc.invalidateQueries({ queryKey: ['me'] });
  const ack = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/pickup-requests/{requestId}/acknowledge', {
          params: { path: { requestId: requestId! }, header: { 'Idempotency-Key': idem.key() } },
        }),
      ),
    onSuccess: (r) => {
      qc.setQueryData(keys.pickup(r.id), r);
      refresh();
    },
  });
  const cancel = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/pickup-requests/{requestId}/cancel', {
          params: { path: { requestId: requestId! } },
          body: {},
        }),
      ),
    onSuccess: (r) => {
      qc.setQueryData(keys.pickup(r.id), r);
      refresh();
    },
  });
  if (req.isPending) return <LoadingView />;
  if (req.error)
    return (
      <Screen header={<Header title={t('app.pickup.title')} />}>
        <ErrorView message={messageFor(req.error)} onRetry={() => req.refetch()} />
      </Screen>
    );
  const r = req.data;
  const err = ack.error ?? cancel.error;
  const child = children.data?.items.find((k) => k.studentId === r.studentId);
  const className =
    child && `${child.className}${child.sectionName ? ` ${child.sectionName}` : ''}`;
  const by = r.requestedBy?.isMe
    ? t('app.pickup.you')
    : (r.requestedBy?.fullName ?? t('app.pickup.anotherGuardian'));
  const closed = r.state === 'cancelled' || r.state === 'resolved';
  const heroBg =
    r.state === 'acknowledged'
      ? c.tones.success.fg
      : r.state === 'exception'
        ? c.tones.warning.fg
        : closed
          ? c.tones.neutral.fg
          : c.primary;
  return (
    <Screen
      testID="pickup-status-screen"
      header={
        <Header
          title={
            child
              ? `${child.preferredName ?? child.firstName} ${child.lastName}`
              : r.studentFirstName
          }
          subtitle={[className, r.tenantName].filter(Boolean).join(' · ') || undefined}
        />
      }
      contentStyle={{ paddingVertical: 20, gap: 16 }}
      footer={
        r.canAcknowledge || r.canCancel ? (
          <>
            {r.canAcknowledge && (
              <>
                <Button
                  testID="confirm-picked-up"
                  title={t('app.pickup.confirm')}
                  loading={ack.isPending}
                  onPress={() => ack.mutate()}
                  accessibilityHint={t('app.pickup.confirmHint')}
                  style={{ minHeight: 56, borderRadius: 16 }}
                />
                <Text variant="small" style={{ textAlign: 'center' }}>
                  {t('app.pickup.tapOnly', { name: r.studentFirstName })}
                </Text>
              </>
            )}
            {r.canCancel && (
              <Button
                testID="cancel-request"
                title={t('app.pickup.cancel')}
                variant="dangerGhost"
                loading={cancel.isPending}
                onPress={() =>
                  Alert.alert(
                    t('app.pickup.cancelQuestion'),
                    t('app.pickup.cancelNote', { name: r.studentFirstName }),
                    [
                      { text: t('app.pickup.keep'), style: 'cancel' },
                      {
                        text: t('app.pickup.cancel'),
                        style: 'destructive',
                        onPress: () => cancel.mutate(),
                      },
                    ],
                  )
                }
              />
            )}
          </>
        ) : undefined
      }
    >
      {err && <Banner tone="danger" message={messageFor(err)} />}
      <View style={{ backgroundColor: heroBg, borderRadius: 20, padding: 20, gap: 6 }}>
        <Text style={{ fontSize: 13, fontWeight: '600', color: c.primaryText }}>
          {labels.pickupState[r.state]}
        </Text>
        <Text
          accessibilityLiveRegion="polite"
          style={{ fontSize: 22, lineHeight: 28, fontWeight: '800', color: c.primaryText }}
        >
          {statusText(r.state, r.studentFirstName)}
        </Text>
        {r.position && r.state === 'requested' && (
          <Text style={{ fontSize: 14, color: c.primaryText }}>
            {t('app.pickup.position', { position: r.position })}
          </Text>
        )}
      </View>
      <Card style={{ padding: 18, gap: 18 }}>
        <Step
          done
          title={t('app.pickup.requested')}
          detail={t('app.pickup.requestedDetail', { time: formatTime(r.requestedAt), by })}
        />
        {/* Optional step: only schools that use it send a time (ADR-0008). */}
        {(r.sentOutAt || r.state === 'sent_out') && (
          <Step
            done
            title={t('app.pickup.sentOut')}
            detail={r.sentOutAt ? formatTime(r.sentOutAt) : undefined}
          />
        )}
        {closed ? (
          <Step
            done={r.state === 'resolved'}
            title={labels.pickupState[r.state]}
            detail={r.closedAt ? formatTime(r.closedAt) : undefined}
          />
        ) : (
          <Step
            done={!!r.acknowledgedAt}
            title={t('app.pickup.pickedUp')}
            detail={
              r.acknowledgedAt
                ? t('app.pickup.confirmed', { time: formatTime(r.acknowledgedAt) })
                : t('app.pickup.waiting')
            }
          />
        )}
      </Card>
      {r.state === 'exception' && <Banner tone="warning" message={t('app.pickup.exception')} />}
    </Screen>
  );
}

function Step({ done, title, detail }: { done: boolean; title: string; detail?: string }) {
  const { c } = useTheme();
  return (
    <View
      accessible
      accessibilityLabel={t(done ? 'app.pickup.stepDone' : 'app.pickup.stepNotDone', {
        title,
        detail: detail ?? '',
      })}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}
    >
      <View
        style={{
          width: 28,
          height: 28,
          borderRadius: 14,
          alignItems: 'center',
          justifyContent: 'center',
          backgroundColor: done ? c.tones.success.fg : c.surface,
          borderWidth: done ? 0 : 2,
          borderColor: c.borderStrong,
        }}
      >
        <Icon
          name="check"
          size={16}
          strokeWidth={3}
          color={done ? c.primaryText : c.borderStrong}
        />
      </View>
      <View style={{ flex: 1 }}>
        <Text style={{ fontSize: 16, fontWeight: '700' }}>{title}</Text>
        {detail && (
          <Text variant="small" style={{ fontWeight: '600' }}>
            {detail}
          </Text>
        )}
      </View>
    </View>
  );
}
