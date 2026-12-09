import { router } from 'expo-router';
import { useRef } from 'react';
import { Pressable, RefreshControl, ScrollView, View, type LayoutChangeEvent } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { ChildSummary, GuardianTenantContext } from '@homebell/contracts';
import { errorMessage, formatDate, formatTime, labels, t } from '@homebell/copy';
import { keys, messageFor } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { greeting } from '@/features/day-label';
import { statusText } from '@/features/status';
import {
  Avatar,
  Banner,
  Button,
  Card,
  EmptyState,
  ErrorView,
  LoadingView,
  Logo,
  Row,
  StateBadge,
  Text,
} from '@/ui/components';
import { useTheme } from '@/ui/theme';

function SchoolBanner({ s }: { s: GuardianTenantContext }) {
  if (s.operationalMode !== 'full')
    return (
      <Banner
        tone="warning"
        title={t('app.home.paused', { school: s.tenantName })}
        message={t('app.home.pausedNote')}
      />
    );
  if (s.guardianState === 'blocked')
    return <Banner tone="danger" title={s.tenantName} message={errorMessage('GUARDIAN_BLOCKED')} />;
  if (s.guardianState === 'deactivated')
    return (
      <Banner tone="danger" title={s.tenantName} message={errorMessage('GUARDIAN_DEACTIVATED')} />
    );
  if (s.guardianState === 'expired')
    return (
      <Banner
        tone="warning"
        title={s.tenantName}
        message={errorMessage('GUARDIAN_ACCESS_EXPIRED')}
      />
    );
  if (s.guardianState === 'revoked')
    return (
      <Banner tone="warning" title={s.tenantName} message={errorMessage('GUARDIAN_REVOKED')} />
    );
  return null;
}

const nameOf = (k: ChildSummary) => `${k.preferredName ?? k.firstName} ${k.lastName}`;

function ChildCard({
  child,
  index,
  requestTestID,
  onLayout,
}: {
  child: ChildSummary;
  index: number;
  requestTestID?: string;
  onLayout: (e: LayoutChangeEvent) => void;
}) {
  const r = child.activeRequest;
  const confirm = !!r?.canAcknowledge && r.state === 'sent_out';
  return (
    <View onLayout={onLayout}>
      <Card testID={`child-${child.firstName}`} style={{ gap: 12 }}>
        <Row style={{ gap: 10 }}>
          <Avatar name={nameOf(child)} index={index} />
          <View style={{ flex: 1 }}>
            <Text variant="heading">{nameOf(child)}</Text>
            <Text variant="small" style={{ fontWeight: '600' }}>
              {child.className}
              {child.sectionName ? ` ${child.sectionName}` : ''}
            </Text>
          </View>
          {r && <StateBadge group="pickup" value={r.state} label={labels.pickupState[r.state]} />}
        </Row>
        {r ? (
          <>
            <Text style={{ fontSize: 14 }}>
              {statusText(r.state, child.preferredName ?? child.firstName)}
            </Text>
            <Button
              testID={`open-request-${child.firstName}`}
              title={confirm ? t('app.home.confirmPickedUp') : t('app.home.viewStatus')}
              size="md"
              variant={r.state === 'sent_out' ? 'primary' : 'secondary'}
              onPress={() =>
                router.push({ pathname: '/pickup/[requestId]', params: { requestId: r.id } })
              }
            />
          </>
        ) : child.pickup.eligible ? (
          <Button
            testID={requestTestID}
            title={t('app.home.requestPickup')}
            accessibilityHint={t('app.home.forChild', { name: nameOf(child) })}
            size="md"
            icon="bell"
            onPress={() =>
              router.push({
                pathname: '/request',
                params: { tenantId: child.tenantId, studentId: child.studentId },
              })
            }
          />
        ) : (
          <Text variant="muted" style={{ fontSize: 13 }}>
            {child.pickup.reasonCode === 'OUTSIDE_DISMISSAL_WINDOW' && child.pickup.windowOpensAt
              ? t('app.home.opensAt', { time: formatTime(child.pickup.windowOpensAt) })
              : errorMessage(child.pickup.reasonCode)}
          </Text>
        )}
      </Card>
    </View>
  );
}

export default function HomeScreen() {
  const { client } = useServices();
  const { me } = useSession();
  const { c } = useTheme();
  const { top } = useSafeAreaInsets();
  const scroll = useRef<React.ComponentRef<typeof ScrollView>>(null);
  // Where each school block and child card starts, so an avatar can scroll to its card.
  const schoolY = useRef<Record<string, number>>({});
  const cardY = useRef<Record<string, number>>({});
  const children = useQuery({
    queryKey: keys.children,
    queryFn: () => unwrap(client.GET('/v1/me/children')),
    refetchInterval: 30_000,
  });
  if (children.isPending) return <LoadingView label={t('app.home.loading')} />;
  const data = children.data;
  const items = data?.items ?? [];
  const tenants = data?.tenants ?? [];
  const now = new Date();
  const firstName = me?.fullName.trim().split(/\s+/)[0];
  return (
    <View style={{ flex: 1, backgroundColor: c.bg }} testID="home-screen">
      <View style={{ paddingTop: top + 14, paddingHorizontal: 20, paddingBottom: 10, gap: 12 }}>
        <Row>
          <Logo size={36} />
          <View style={{ flex: 1 }}>
            <Text style={{ fontSize: 17, fontWeight: '800' }}>HomeBell</Text>
            {tenants.length === 1 && (
              <Text variant="small" style={{ fontWeight: '600' }}>
                {tenants[0]!.tenantName}
              </Text>
            )}
          </View>
        </Row>
        <View style={{ gap: 2 }}>
          <Text accessibilityRole="header" style={{ fontSize: 22, fontWeight: '800' }}>
            {firstName
              ? t('app.home.greetingName', { greeting: greeting(now.getHours()), name: firstName })
              : greeting(now.getHours())}
          </Text>
          <Text variant="muted">
            {formatDate(now.toISOString(), { weekday: 'long', day: 'numeric', month: 'long' })}
          </Text>
        </View>
        {items.length > 1 && (
          <ScrollView
            horizontal
            showsHorizontalScrollIndicator={false}
            contentContainerStyle={{ gap: 6 }}
            style={{ flexGrow: 0 }}
          >
            {items.map((k, i) => (
              <Pressable
                key={`${k.tenantId}${k.studentId}`}
                accessibilityRole="button"
                accessibilityLabel={t('app.home.show', { name: nameOf(k) })}
                onPress={() =>
                  scroll.current?.scrollTo({
                    y:
                      (schoolY.current[k.tenantId] ?? 0) +
                      (cardY.current[k.tenantId + k.studentId] ?? 0) -
                      8,
                    animated: true,
                  })
                }
                style={{ alignItems: 'center', gap: 4, minWidth: 64 }}
              >
                <Avatar name={nameOf(k)} index={i} size={46} />
                <Text style={{ fontSize: 11, fontWeight: '700', color: c.tones.neutral.fg }}>
                  {k.preferredName ?? k.firstName}
                </Text>
              </Pressable>
            ))}
          </ScrollView>
        )}
      </View>
      <ScrollView
        ref={scroll}
        contentContainerStyle={{ paddingTop: 4, paddingHorizontal: 20, paddingBottom: 16, gap: 14 }}
        refreshControl={
          <RefreshControl
            refreshing={children.isRefetching}
            onRefresh={() => void children.refetch()}
          />
        }
      >
        {children.error && (
          <ErrorView message={messageFor(children.error)} onRetry={() => children.refetch()} />
        )}
        {data && items.length === 0 && (
          <EmptyState title={t('app.home.noChildren')} message={t('app.home.noChildrenNote')} />
        )}
        {tenants.map((s) => {
          const kids = items.filter((k) => k.tenantId === s.tenantId);
          const requestable = kids.filter((k) => k.pickup.eligible && !k.activeRequest);
          const requestTestID = `request-pickup-${s.tenantName.split(' ')[0]}`;
          const heading = [
            tenants.length > 1 ? s.tenantName : null,
            s.kind === 'additional' ? t('app.home.additional') : null,
          ].filter(Boolean);
          return (
            <View
              key={s.tenantId}
              style={{ gap: 14 }}
              onLayout={(e) => {
                schoolY.current[s.tenantId] = e.nativeEvent.layout.y;
              }}
            >
              {heading.length > 0 && (
                <Text variant="small" style={{ fontWeight: '700', letterSpacing: 0.5 }}>
                  {heading.join(' · ')}
                </Text>
              )}
              <SchoolBanner s={s} />
              {requestable.length > 1 && (
                <Button
                  testID={requestTestID}
                  title={t('app.home.requestFor', { count: requestable.length })}
                  size="md"
                  variant="accent"
                  icon="users"
                  onPress={() =>
                    router.push({ pathname: '/request', params: { tenantId: s.tenantId } })
                  }
                />
              )}
              {kids.map((k) => (
                <ChildCard
                  key={k.studentId}
                  child={k}
                  index={items.indexOf(k)}
                  requestTestID={
                    requestable.length === 1 && requestable[0] === k ? requestTestID : undefined
                  }
                  onLayout={(e) => {
                    cardY.current[k.tenantId + k.studentId] = e.nativeEvent.layout.y;
                  }}
                />
              ))}
            </View>
          );
        })}
        <Text variant="small" style={{ textAlign: 'center' }}>
          {t('app.home.footer')}
        </Text>
      </ScrollView>
    </View>
  );
}
