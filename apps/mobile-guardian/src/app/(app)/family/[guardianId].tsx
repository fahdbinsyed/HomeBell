import { router, useLocalSearchParams } from 'expo-router';
import { Alert, Share, View } from 'react-native';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatDate, formatDateTime, formatList, formatRelative, labels, t } from '@homebell/copy';
import { codeOf, keys, messageFor } from '@/services/api';
import { useServices } from '@/services/session';
import { Banner, Button, Card, LoadingView, Screen, StateBadge, Text } from '@/ui/components';
import { Header } from '@/ui/header';

export default function ManagedGuardianScreen() {
  const { guardianId } = useLocalSearchParams<{ guardianId: string }>();
  const { client } = useServices();
  const qc = useQueryClient();
  const list = useQuery({
    queryKey: keys.guardians,
    queryFn: () => unwrap(client.GET('/v1/me/guardians')),
  });
  const g = list.data?.items.find((x) => x.guardianId === guardianId);
  const refresh = () => void qc.invalidateQueries({ queryKey: ['me'] });
  const resend = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/guardians/{guardianId}/invitation/resend', {
          params: { path: { guardianId: guardianId! } },
        }),
      ),
    onSuccess: (r) => {
      refresh();
      void Share.share({
        message: t('app.guardian.share', { code: r.code, link: r.deepLink }),
      });
    },
  });
  const decide = useMutation({
    mutationFn: (b: { claimId: string; decision: 'approve' | 'refuse' }) =>
      unwrap(
        client.POST('/v1/me/guardians/{guardianId}/phone-approval', {
          params: { path: { guardianId: guardianId! } },
          body: b,
        }),
      ),
    onSettled: refresh,
  });
  const revoke = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/guardians/{guardianId}/revoke', {
          params: { path: { guardianId: guardianId! } },
        }),
      ),
    onSuccess: () => {
      refresh();
      router.back();
    },
  });
  const extend = useMutation({
    mutationFn: () =>
      unwrap(
        client.PATCH('/v1/me/guardians/{guardianId}', {
          params: { path: { guardianId: guardianId! } },
          body: { validity: { mode: 'permanent' } },
        }),
      ),
    onSuccess: refresh,
  });
  if (list.isPending) return <LoadingView />;
  if (!g)
    return (
      <Screen header={<Header title={t('app.guardian.title')} />}>
        <Banner tone="warning" message={t('app.guardian.gone')} />
      </Screen>
    );
  const err = decide.error ?? resend.error ?? revoke.error ?? extend.error;
  const claim = g.invitation?.state === 'awaiting_approval' ? g.invitation.claim : null;
  const ask = (c: { claimId: string; model: string }, decision: 'approve' | 'refuse') =>
    Alert.alert(
      decision === 'approve'
        ? t('app.guardian.approveQuestion', { name: g.fullName })
        : t('app.guardian.refuseQuestion'),
      decision === 'approve'
        ? t('app.guardian.approveNote', {
            model: c.model,
            children: formatList(g.students.map((s) => s.firstName)),
            name: g.fullName,
          })
        : t('app.guardian.refuseNote'),
      [
        { text: t('app.guardian.notNow'), style: 'cancel' },
        {
          text: decision === 'approve' ? t('app.guardian.approve') : t('app.guardian.refuse'),
          style: decision === 'approve' ? 'default' : 'destructive',
          onPress: () => decide.mutate({ claimId: c.claimId, decision }),
        },
      ],
    );
  return (
    <Screen testID="managed-guardian-screen" header={<Header title={g.fullName} />}>
      <StateBadge
        group="guardian"
        value={g.state}
        label={
          claim
            ? t('app.guardian.waitingYou')
            : g.state === 'pending_activation'
              ? t('app.guardian.invitationSent')
              : labels.guardianState[g.state]
        }
      />
      {err && (
        <Banner
          tone="danger"
          message={
            codeOf(err) === 'INVITATION_ACCOUNT_EXISTS'
              ? t('app.guardian.accountExists')
              : messageFor(err)
          }
        />
      )}
      {claim && (
        <Card testID="phone-approval">
          <Text variant="heading">{t('app.guardian.isThisPhone', { name: g.fullName })}</Text>
          <Text style={{ fontSize: 17, lineHeight: 24 }}>
            {t('app.guardian.usedInvitation', {
              model: claim.model,
              platform:
                claim.platform === 'ios' ? t('app.conflict.iphone') : t('app.conflict.android'),
              date: formatDateTime(claim.claimedAt),
            })}
          </Text>
          <View style={{ gap: 8 }}>
            <Button
              testID="approve-phone"
              title={t('app.guardian.approve')}
              loading={decide.isPending}
              onPress={() => ask(claim, 'approve')}
            />
            <Button
              testID="refuse-phone"
              title={t('app.guardian.refuse')}
              variant="secondary"
              disabled={decide.isPending}
              onPress={() => ask(claim, 'refuse')}
            />
          </View>
        </Card>
      )}
      <Card>
        <Text>
          {labels.relationship[g.relationship]} · {g.maskedPhone}
        </Text>
        <Text variant="muted">
          {t('app.guardian.canPickUp', {
            children: formatList(g.students.map((s) => s.firstName)),
          })}
        </Text>
        <Text variant="muted">
          {g.validity.validUntil
            ? t('app.guardian.accessUntil', {
                mode: labels.validityMode[g.validity.mode],
                date: formatDate(g.validity.validUntil),
              })
            : t('app.guardian.access', { mode: labels.validityMode[g.validity.mode] })}
        </Text>
        {g.invitation && (
          <Text variant="small">
            {t('app.guardian.invitationExpires', {
              state: labels.invitationState[g.invitation.state],
              date: formatDate(g.invitation.expiresAt),
            })}
          </Text>
        )}
        {g.lastPickupAt && (
          <Text variant="small">
            {t('app.guardian.lastPickup', { when: formatRelative(g.lastPickupAt) })}
          </Text>
        )}
      </Card>
      {g.state === 'pending_activation' && !claim && (
        <Button
          title={t('app.guardian.sendNewCode')}
          variant="secondary"
          loading={resend.isPending}
          onPress={() => resend.mutate()}
        />
      )}
      {g.state === 'expired' && (
        <Button
          title={t('app.guardian.extend')}
          loading={extend.isPending}
          onPress={() => extend.mutate()}
        />
      )}
      {g.state !== 'revoked' && (
        <Button
          testID="revoke-guardian"
          title={t('app.guardian.remove')}
          variant="danger"
          loading={revoke.isPending}
          onPress={() => revoke.mutate()}
          accessibilityHint={t('app.guardian.removeHint')}
        />
      )}
    </Screen>
  );
}
