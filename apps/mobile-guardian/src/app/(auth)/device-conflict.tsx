import { router } from 'expo-router';
import { ActivityIndicator, Alert, View } from 'react-native';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatDate, formatRelative, t } from '@homebell/copy';
import { messageFor, useIdempotencyKey } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { Banner, Button, Card, Screen, Text } from '@/ui/components';
import { Icon } from '@/ui/icons';
import { useTheme } from '@/ui/theme';

/** Transfer-or-buy (business rule 3.3; ADR-0009/0010/0017). Same flow on Android and iOS. */
export default function DeviceConflictScreen() {
  const { client } = useServices();
  const { signIn } = useSession();
  const { c } = useTheme();
  const idem = useIdempotencyKey();
  const conflict = flow.conflict;
  const transfer = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/auth/device-transfer', {
          params: { header: { 'Idempotency-Key': idem.key() } },
          body: { conflictToken: conflict!.conflictToken },
        }),
      ),
    onSuccess: async (r) => {
      flow.phone = '';
      await signIn(r.tokens, r.me);
      router.replace('/');
    },
  });
  const buy = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/auth/device-conflict/limited-session', {
          body: { conflictToken: conflict!.conflictToken },
        }),
      ),
    onSuccess: async (tokens) => {
      flow.phone = '';
      await signIn(tokens);
      router.replace('/family/add');
    },
  });
  if (!conflict)
    return (
      <Screen>
        <Banner tone="warning" message={t('app.conflict.timedOut')} />
        <Button title={t('app.conflict.startAgain')} onPress={() => router.replace('/welcome')} />
      </Screen>
    );
  const d = conflict.activeDevice;
  const err = transfer.error ?? buy.error;
  const busy = transfer.isPending || buy.isPending;
  return (
    <Screen
      testID="device-conflict-screen"
      contentStyle={{ paddingHorizontal: 22, paddingTop: 40, gap: 18 }}
    >
      <View
        style={{
          width: 64,
          height: 64,
          borderRadius: 20,
          backgroundColor: c.tones.warning.bg,
          alignItems: 'center',
          justifyContent: 'center',
        }}
      >
        <Icon name="phone" size={32} color={c.warningStrong} />
      </View>
      <View style={{ gap: 6 }}>
        <Text variant="title" accessibilityRole="header" style={{ lineHeight: 30 }}>
          {t('app.conflict.title')}
        </Text>
        <Text variant="muted" style={sub}>
          {t('app.conflict.intro')}
        </Text>
        <Text variant="small">
          {t('app.conflict.activePhone', {
            model: d.model,
            platform: d.platform === 'ios' ? t('app.conflict.iphone') : t('app.conflict.android'),
            since: formatDate(d.activatedAt),
            seen: formatRelative(d.lastSeenAt),
          })}
        </Text>
      </View>
      {err && <Banner tone="danger" message={messageFor(err)} />}
      {conflict.transfer.allowed ? (
        <Card
          testID="transfer-device"
          accessibilityLabel={t('app.conflict.move')}
          disabled={busy}
          style={[option, { borderColor: c.primary }]}
          onPress={() =>
            Alert.alert(t('app.conflict.moveQuestion'), t('app.conflict.moveWarning'), [
              { text: t('app.conflict.notNow'), style: 'cancel' },
              { text: t('app.conflict.moveAccount'), onPress: () => transfer.mutate() },
            ])
          }
        >
          <Text variant="heading">{t('app.conflict.move')}</Text>
          <Text variant="muted" style={sub}>
            {t('app.conflict.moveNote')}
          </Text>
          {transfer.isPending ? (
            <ActivityIndicator color={c.primary} style={{ alignSelf: 'flex-start' }} />
          ) : (
            <Text style={{ fontSize: 12, fontWeight: '700', color: c.tones.success.fg }}>
              {conflict.transfer.overrideActive
                ? t('app.conflict.allowedOverride')
                : t('app.conflict.allowedNow')}
            </Text>
          )}
        </Card>
      ) : (
        <Card style={[option, { borderStyle: 'dashed', borderColor: c.borderStrong }]}>
          <Text variant="heading">{t('app.conflict.notYet')}</Text>
          <Text variant="muted" style={sub}>
            {t('app.conflict.moveAgainOn', { date: formatDate(conflict.transfer.cooldownEndsAt) })}
          </Text>
        </Card>
      )}
      {conflict.purchase.available && (
        <Card
          testID="buy-license"
          accessibilityLabel={t('app.conflict.someoneElse')}
          disabled={busy}
          style={option}
          onPress={() => buy.mutate()}
        >
          <Text variant="heading">{t('app.conflict.someoneElse')}</Text>
          <Text variant="muted" style={sub}>
            {t('app.conflict.someoneElseNote')}
          </Text>
          {buy.isPending && (
            <ActivityIndicator color={c.primary} style={{ alignSelf: 'flex-start' }} />
          )}
        </Card>
      )}
      <Card style={option}>
        <Text variant="heading">{t('app.conflict.differentPerson')}</Text>
        <Text variant="muted" style={sub}>
          {t('app.conflict.differentPersonNote')}
        </Text>
      </Card>
      <Button
        title={t('common.cancel')}
        variant="ghost"
        onPress={() => router.replace('/welcome')}
      />
      <View style={{ flex: 1 }} />
      <Text variant="small" style={{ textAlign: 'center' }}>
        {t('app.conflict.noSharing')}
      </Text>
    </Screen>
  );
}

const option = { padding: 18, gap: 6, borderRadius: 18, borderWidth: 1.5 } as const;
const sub = { fontSize: 13, lineHeight: 19 } as const;
