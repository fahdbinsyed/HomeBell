import { router } from 'expo-router';
import { useState, type ReactNode } from 'react';
import { Pressable, View } from 'react-native';
import { useMutation, useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { AdditionalGuardian } from '@homebell/contracts';
import { daysUntil, formatDate, formatList, labels, t } from '@homebell/copy';
import { keys, messageFor } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { useSignInMethod, useSignOutWithWarning } from '@/features/sign-in-code';
import { offeredLanguages } from '@/features/language';
import { LanguagePicker } from '@/features/language-picker';
import {
  Avatar,
  Badge,
  Banner,
  Button,
  Card,
  ErrorView,
  Field,
  Row,
  Screen,
  StateBadge,
  Text,
} from '@/ui/components';
import { Icon } from '@/ui/icons';
import { useTheme } from '@/ui/theme';

/** "Driver · Until 31 Dec 2026", or for an open invitation "Grandparent · Invitation sent · …". */
function guardianDetail(g: AdditionalGuardian): string {
  const relation = labels.relationship[g.relationship];
  if (g.invitation?.state === 'awaiting_approval')
    return `${relation} · ${labels.invitationState.awaiting_approval}`;
  if (g.state === 'pending_activation') {
    const left = daysUntil(g.invitation?.expiresAt);
    const expiry =
      left === null
        ? null
        : left <= 0
          ? t('app.account.expired')
          : t('app.account.expiresIn', { count: left });
    return [relation, t('app.account.invitationSent'), expiry].filter(Boolean).join(' · ');
  }
  const until = g.validity.validUntil;
  return `${relation} · ${until ? t('app.account.until', { date: formatDate(until) }) : labels.validityMode[g.validity.mode]}`;
}

/** Mockup screen "Guardians & device": guardians, this phone, then the settings it leaves out. */
export default function AccountScreen() {
  const { me, refreshMe, limited } = useSession();
  const signOut = useSignOutWithWarning();
  const { method } = useSignInMethod();
  const { client, mock } = useServices();
  const { c } = useTheme();
  const [name, setName] = useState(me?.fullName ?? '');
  const own = me?.guardianProfiles.find((p) => p.kind === 'primary');
  const children = useQuery({
    queryKey: keys.children,
    queryFn: () => unwrap(client.GET('/v1/me/children')),
  });
  const guardians = useQuery({
    queryKey: keys.guardians,
    queryFn: () => unwrap(client.GET('/v1/me/guardians')),
    enabled: !!own,
  });
  const seats = useQuery({
    queryKey: keys.seats,
    queryFn: () => unwrap(client.GET('/v1/me/license-seats')),
    enabled: !!own,
  });
  const device = useQuery({
    queryKey: keys.device,
    queryFn: () => unwrap(client.GET('/v1/me/device')),
  });
  const save = useMutation({
    mutationFn: () => unwrap(client.PATCH('/v1/me/profile', { body: { fullName: name.trim() } })),
    onSuccess: () => refreshMe(),
  });
  const languages = offeredLanguages(me?.guardianProfiles.map((p) => p.languages));
  const mine = children.data?.items.filter((k) => k.myRole === 'primary') ?? [];
  const others = guardians.data?.items ?? [];
  const available = seats.data?.items.filter((s) => s.state === 'available').length ?? 0;
  const phone = device.data?.currentDevice;
  return (
    <Screen testID="account-screen">
      <View style={{ gap: 2 }}>
        <Text variant="title" accessibilityRole="header">
          {t('app.account.title')}
        </Text>
        <Text variant="muted" style={{ fontSize: 13 }}>
          {[
            me?.fullName,
            me?.maskedPhone,
            own ? t('app.account.primaryGuardian') : t('app.account.additionalGuardian'),
          ]
            .filter(Boolean)
            .join(' · ')}
        </Text>
      </View>
      {own ? (
        <Card style={{ paddingTop: 6, paddingBottom: 12, gap: 0 }}>
          <Row style={{ paddingTop: 10, paddingBottom: 4, justifyContent: 'space-between' }}>
            <Text variant="heading">{t('app.account.guardians')}</Text>
            <Text variant="small" style={{ fontWeight: '600', flexShrink: 1 }}>
              {formatList(mine.map((k) => k.preferredName ?? k.firstName))}
            </Text>
          </Row>
          {(guardians.error || seats.error) && (
            <ErrorView
              message={messageFor(guardians.error ?? seats.error)}
              onRetry={() => {
                void guardians.refetch();
                void seats.refetch();
              }}
            />
          )}
          <Person
            name={me?.fullName ?? ''}
            title={t('app.account.you', { name: me?.fullName ?? '' })}
            index={3}
            detail={[
              mine[0] && labels.relationship[mine[0].relationship],
              t('app.account.primary'),
              t('app.account.included'),
            ]
              .filter(Boolean)
              .join(' · ')}
            badge={
              <StateBadge
                group="guardian"
                value={own.state}
                label={labels.guardianState[own.state]}
              />
            }
            last={others.length === 0}
          />
          {others.map((g, i) => {
            const pending = g.state === 'pending_activation';
            const pendingLabel =
              g.invitation?.state === 'awaiting_approval'
                ? t('app.account.approvePhone')
                : t('app.account.pending');
            return (
              <Person
                key={g.guardianId}
                name={g.fullName}
                title={g.fullName}
                index={i}
                muted={g.state !== 'active'}
                detail={guardianDetail(g)}
                badge={
                  pending ? (
                    <Badge tone="warning" label={pendingLabel} />
                  ) : (
                    <StateBadge
                      group="guardian"
                      value={g.state}
                      label={labels.guardianState[g.state]}
                    />
                  )
                }
                last={i === others.length - 1}
                label={`${g.fullName}, ${guardianDetail(g)}, ${pending ? pendingLabel : labels.guardianState[g.state]}`}
                onPress={() =>
                  router.push({
                    pathname: '/family/[guardianId]',
                    params: { guardianId: g.guardianId },
                  })
                }
              />
            );
          })}
          <Button
            testID="add-guardian"
            title={t('app.account.addGuardian')}
            size="md"
            onPress={() => router.push('/family/add')}
            style={{ marginTop: 4 }}
          />
          {seats.data && seats.data.items.length > 0 && (
            <View style={{ paddingTop: 10, gap: 2 }}>
              <Text variant="small" style={{ fontWeight: '700' }}>
                {t('app.account.licenses', { count: available })}
              </Text>
              {seats.data.items.map((s) => (
                <Text key={s.id} variant="small">
                  {t('app.account.seat', {
                    source: labels.seatSource[s.source],
                    state: labels.seatState[s.state],
                    date: formatDate(s.termEndsAt),
                    used: s.reassignmentsUsed,
                    limit: s.reassignmentsLimit,
                  })}
                </Text>
              ))}
            </View>
          )}
        </Card>
      ) : (
        <Banner tone="info" message={t('app.account.onlyPrimary')} />
      )}
      <Card
        testID="open-device"
        accessibilityLabel={t('app.account.phoneA11y')}
        onPress={() => router.push('/device')}
      >
        <Text variant="heading">{t('app.account.thisPhone')}</Text>
        {device.error && <Text variant="small">{messageFor(device.error)}</Text>}
        {phone && (
          <Row style={{ gap: 12 }}>
            <View
              style={{
                width: 42,
                height: 42,
                borderRadius: 12,
                alignItems: 'center',
                justifyContent: 'center',
                backgroundColor: c.bg,
              }}
            >
              <Icon name="phone" color={c.text} />
            </View>
            <View style={{ flex: 1 }}>
              <Text variant="label">
                {phone.model} ·{' '}
                {device.data?.isActiveDevice ? t('app.account.active') : t('app.account.notActive')}
              </Text>
              <Text variant="small" style={{ fontWeight: '600' }}>
                {t('app.account.phoneSince', { date: formatDate(phone.activatedAt) })}
              </Text>
            </View>
          </Row>
        )}
        <Text variant="small" style={{ lineHeight: 17 }}>
          {method === 'school_code' ? t('app.account.moveCode') : t('app.account.moveOtp')}
        </Text>
      </Card>
      <Card style={{ gap: 12 }}>
        <Text variant="heading">{t('app.account.schools')}</Text>
        {me?.guardianProfiles.map((p) => (
          <Row key={p.guardianId} style={{ justifyContent: 'space-between' }}>
            <View style={{ flex: 1 }}>
              <Text variant="label">{p.tenantName}</Text>
              <Text variant="small" style={{ fontWeight: '600' }}>
                {p.kind === 'primary' ? t('app.account.primary') : t('app.account.additional')}
              </Text>
            </View>
            <StateBadge group="guardian" value={p.state} label={labels.guardianState[p.state]} />
          </Row>
        ))}
        {method === 'school_code' && (
          <>
            <Button
              testID="add-school-code"
              title={t('app.account.addSchoolCode')}
              variant="secondary"
              size="md"
              onPress={() => router.push('/enter-code')}
            />
            <Button
              testID="add-invitation"
              title={t('app.account.addInvitation')}
              variant="secondary"
              size="md"
              onPress={() => router.push('/add-invitation')}
            />
          </>
        )}
      </Card>
      {languages.length > 1 && (
        <Card style={{ gap: 12 }}>
          <Text variant="heading">{t('language.title')}</Text>
          <LanguagePicker
            codes={languages}
            onChosen={(locale) => {
              // Notifications follow the same choice (the server writes them).
              if (!limited)
                void client.PATCH('/v1/me/profile', { body: { locale } }).catch(() => undefined);
            }}
          />
        </Card>
      )}
      <Card style={{ gap: 12 }}>
        <Text variant="heading">{t('app.account.yourName')}</Text>
        {save.error && <Banner tone="danger" message={messageFor(save.error)} />}
        <Field
          label={t('app.account.displayName')}
          value={name}
          onChangeText={setName}
          autoComplete="name"
        />
        <Button
          title={t('app.account.saveName')}
          variant="secondary"
          size="md"
          loading={save.isPending}
          disabled={!name.trim() || name.trim() === me?.fullName}
          onPress={() => save.mutate()}
        />
      </Card>
      {mock && (
        <Button
          testID="open-developer"
          title="Developer: mock scenarios"
          variant="ghost"
          onPress={() => router.push('/developer')}
        />
      )}
      <Button
        testID="sign-out"
        title={t('common.signOut')}
        variant="dangerGhost"
        onPress={() => signOut()}
      />
    </Screen>
  );
}

function Person({
  name,
  title,
  index,
  muted,
  detail,
  badge,
  last,
  label,
  onPress,
}: {
  name: string;
  title: string;
  index: number;
  muted?: boolean;
  detail: string;
  badge?: ReactNode;
  last?: boolean;
  label?: string;
  onPress?: () => void;
}) {
  const { c } = useTheme();
  return (
    <Pressable
      disabled={!onPress}
      accessible={!!onPress}
      accessibilityRole={onPress ? 'button' : undefined}
      accessibilityLabel={label}
      onPress={onPress}
      style={({ pressed }) => ({
        flexDirection: 'row',
        alignItems: 'center',
        gap: 12,
        paddingVertical: 12,
        borderBottomWidth: last ? 0 : 1,
        borderBottomColor: c.line,
        opacity: pressed ? 0.7 : 1,
      })}
    >
      <Avatar name={name} index={index} size={42} muted={muted} />
      <View style={{ flex: 1 }}>
        <Text variant="label" style={{ fontWeight: '800' }}>
          {title}
        </Text>
        <Text variant="small" style={{ fontWeight: '600' }}>
          {detail}
        </Text>
      </View>
      {badge}
    </Pressable>
  );
}
