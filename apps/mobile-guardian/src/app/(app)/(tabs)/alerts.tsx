import { router } from 'expo-router';
import { useEffect } from 'react';
import { RefreshControl, SectionList, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { NotificationType } from '@homebell/contracts';
import { formatDate, formatTime, t } from '@homebell/copy';
import type { Tone } from '@homebell/design-tokens';
import { dayLabel } from '@/features/day-label';
import { keys, messageFor } from '@/services/api';
import { useServices } from '@/services/session';
import { Button, Card, EmptyState, ErrorView, LoadingView, Text } from '@/ui/components';
import { useTheme } from '@/ui/theme';

/** Short tag per kind of message, as in the mockup (text in the catalog: app.alerts.tag). */
const TAG: Record<NotificationType, Tone> = {
  pickup_status: 'success',
  pickup_reminder: 'danger',
  access_changed: 'warning',
  invitation_redeemed: 'info',
  device_transferred: 'warning',
  phone_approval_needed: 'warning',
  license_expiring: 'warning',
  tenant_notice: 'info',
  system: 'neutral',
};

export default function AlertsScreen() {
  const { client, push } = useServices();
  const { c, tone } = useTheme();
  const { top } = useSafeAreaInsets();
  const qc = useQueryClient();
  const q = useQuery({
    queryKey: keys.notifications,
    queryFn: () => unwrap(client.GET('/v1/me/notifications', { params: { query: { limit: 50 } } })),
  });
  const readAll = useMutation({
    mutationFn: () => client.POST('/v1/me/notifications/read', { body: { all: true } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.notifications }),
  });
  // Ask for notification permission in context (Android 13+ / iOS), then register the token.
  useEffect(() => {
    void (async () => {
      if (
        (await push.getPermission()) === 'undetermined' &&
        (await push.requestPermission()) === 'granted'
      ) {
        const token = await push.getToken();
        if (token) await client.POST('/v1/me/push-tokens', { body: token });
      }
    })();
  }, [client, push]);
  if (q.isPending) return <LoadingView />;
  const items = q.data?.items ?? [];
  const sections: { title: string; data: typeof items }[] = [];
  for (const n of items) {
    const title = dayLabel(n.createdAt) ?? formatDate(n.createdAt);
    const last = sections[sections.length - 1];
    if (last?.title === title) last.data.push(n);
    else sections.push({ title, data: [n] });
  }
  return (
    <SectionList
      testID="alerts-screen"
      style={{ backgroundColor: c.bg }}
      contentContainerStyle={{ paddingHorizontal: 20, paddingBottom: 20 }}
      stickySectionHeadersEnabled={false}
      sections={sections}
      keyExtractor={(n) => n.id}
      refreshControl={
        <RefreshControl refreshing={q.isRefetching} onRefresh={() => void q.refetch()} />
      }
      ListHeaderComponent={
        <>
          <View
            style={{
              flexDirection: 'row',
              alignItems: 'center',
              justifyContent: 'space-between',
              minHeight: 48,
              marginTop: top + 14,
            }}
          >
            <Text variant="title" accessibilityRole="header">
              {t('app.tabs.inbox')}
            </Text>
            {(q.data?.unreadCount ?? 0) > 0 && (
              <Button
                title={t('app.alerts.markAllRead')}
                variant="ghost"
                loading={readAll.isPending}
                onPress={() => readAll.mutate()}
                style={{ paddingHorizontal: 12 }}
              />
            )}
          </View>
          {q.error && <ErrorView message={messageFor(q.error)} onRetry={() => q.refetch()} />}
        </>
      }
      ListEmptyComponent={
        <EmptyState title={t('app.alerts.none')} message={t('app.alerts.noneNote')} />
      }
      renderSectionHeader={({ section }) => (
        <Text
          variant="small"
          accessibilityRole="header"
          style={{
            fontWeight: '700',
            letterSpacing: 0.5,
            textTransform: 'uppercase',
            paddingTop: 6,
            paddingBottom: 10,
          }}
        >
          {section.title}
        </Text>
      )}
      renderItem={({ item }) => {
        const type = item.type in TAG ? item.type : 'system';
        const x = tone(TAG[type]);
        const requestId = item.data?.pickupRequestId;
        const guardianId =
          item.type === 'phone_approval_needed' ? item.data?.guardianId : undefined;
        return (
          <Card
            accessibilityLabel={`${item.readAt ? '' : t('app.alerts.unread')}${item.title}. ${item.body} ${formatTime(item.createdAt)}`}
            onPress={
              requestId
                ? () => router.push({ pathname: '/pickup/[requestId]', params: { requestId } })
                : guardianId
                  ? () => router.push({ pathname: '/family/[guardianId]', params: { guardianId } })
                  : undefined
            }
            style={{
              flexDirection: 'row',
              gap: 12,
              borderRadius: 16,
              padding: 14,
              marginBottom: 10,
              borderColor: item.readAt ? c.border : c.primary,
            }}
          >
            <View
              importantForAccessibility="no-hide-descendants"
              style={{
                width: 40,
                height: 40,
                borderRadius: 12,
                alignItems: 'center',
                justifyContent: 'center',
                backgroundColor: x.bg,
              }}
            >
              <Text
                style={{ fontSize: 11, fontWeight: '800', color: x.fg }}
                maxFontSizeMultiplier={1}
              >
                {t(`app.alerts.tag.${type}`)}
              </Text>
            </View>
            <View style={{ flex: 1, gap: 3 }}>
              <View style={{ flexDirection: 'row', gap: 8 }}>
                <Text style={{ flex: 1, fontSize: 14, fontWeight: '800' }}>{item.title}</Text>
                <Text variant="small">{formatTime(item.createdAt)}</Text>
              </View>
              <Text style={{ fontSize: 13, lineHeight: 18, color: c.tones.neutral.fg }}>
                {item.body}
              </Text>
            </View>
          </Card>
        );
      }}
    />
  );
}
