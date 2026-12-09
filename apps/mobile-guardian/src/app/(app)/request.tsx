import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { I18nManager, Pressable, View } from 'react-native';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { ChildSummary, CreatePickupResult } from '@homebell/contracts';
import { errorMessage, labels, t } from '@homebell/copy';
import { getPickupLocation } from '@/platform/location';
import { statusText } from '@/features/status';
import { codeOf, keys, messageFor, metaOf, useIdempotencyKey } from '@/services/api';
import { useServices } from '@/services/session';
import {
  Avatar,
  Banner,
  Button,
  Card,
  CheckMark,
  Field,
  LoadingView,
  Screen,
  StateBadge,
  Text,
} from '@/ui/components';
import { Icon } from '@/ui/icons';
import { useTheme } from '@/ui/theme';

const resultRow = {
  flexDirection: 'row',
  alignItems: 'center',
  gap: 10,
  borderRadius: 14,
  paddingHorizontal: 14,
  paddingVertical: 12,
} as const;

export default function RequestPickupScreen() {
  const { tenantId, studentId } = useLocalSearchParams<{ tenantId: string; studentId?: string }>();
  const { c } = useTheme();
  const { client } = useServices();
  const qc = useQueryClient();
  const idem = useIdempotencyKey();
  const children = useQuery({
    queryKey: keys.children,
    queryFn: () => unwrap(client.GET('/v1/me/children')),
  });
  const all = children.data?.items ?? [];
  const here = all.filter((k) => k.tenantId === tenantId);
  const kids = here.filter((k) => k.pickup.eligible && !k.activeRequest);
  const [selected, setSelected] = useState<Record<string, boolean>>({});
  const [note, setNote] = useState('');
  const [result, setResult] = useState<CreatePickupResult | null>(null);
  const [locationIssue, setLocationIssue] = useState<string | null>(null);
  // From a child's own button only that child is ticked; otherwise all of them.
  const isOn = (id: string) => selected[id] ?? (!studentId || studentId === id);
  const chosen = kids.filter((k) => isOn(k.studentId)).map((k) => k.studentId);
  const needsLocation = kids.some((k) => k.pickup.locationRequired);

  const submit = useMutation({
    mutationFn: async () => {
      setLocationIssue(null);
      let location;
      if (needsLocation) {
        const r = await getPickupLocation();
        if (!r.ok) {
          setLocationIssue(
            r.reason === 'denied' ? t('app.request.locationOff') : t('app.request.locationFailed'),
          );
          throw new Error('location');
        }
        location = r.location;
      }
      return unwrap(
        client.POST('/v1/me/pickup-requests', {
          params: { header: { 'Idempotency-Key': idem.key() } },
          body: {
            tenantId: tenantId!,
            studentIds: chosen,
            note: note.trim() || undefined,
            location,
          },
        }),
      );
    },
    onSuccess: (r) => {
      idem.next();
      void qc.invalidateQueries({ queryKey: ['me'] });
      setResult(r);
      if (r.rejected.length === 0 && r.created.length === 1)
        router.replace({
          pathname: '/pickup/[requestId]',
          params: { requestId: r.created[0]!.id },
        });
    },
  });

  if (children.isPending) return <LoadingView />;
  const nameOf = (k: ChildSummary) => `${k.preferredName ?? k.firstName} ${k.lastName}`;
  const avatarOf = (id: string) => {
    const k = all.find((x) => x.studentId === id);
    return k && <Avatar name={nameOf(k)} index={all.indexOf(k)} size={40} />;
  };
  if (result) {
    return (
      <Screen
        testID="request-result"
        footer={<Button title={t('common.done')} onPress={() => router.back()} />}
      >
        <Text variant="title" accessibilityRole="header">
          {result.created.length ? t('app.request.sent') : t('app.request.notSent')}
        </Text>
        {result.created.map((r) => (
          <Card
            key={r.id}
            style={resultRow}
            accessibilityLabel={t('app.request.track', {
              name: r.studentFirstName,
              status: statusText(r.state, r.studentFirstName),
            })}
            onPress={() =>
              router.replace({ pathname: '/pickup/[requestId]', params: { requestId: r.id } })
            }
          >
            {avatarOf(r.studentId)}
            <View style={{ flex: 1, gap: 2 }}>
              <Text style={{ fontWeight: '700' }}>{r.studentFirstName}</Text>
              <Text variant="small" style={{ fontWeight: '600' }}>
                {statusText(r.state, r.studentFirstName)}
              </Text>
            </View>
            <StateBadge group="pickup" value={r.state} label={labels.pickupState[r.state]} />
          </Card>
        ))}
        {result.rejected.map((r) => (
          <Banner
            key={r.studentId}
            tone="warning"
            message={t('app.request.rejected', {
              name:
                all.find((k) => k.studentId === r.studentId)?.firstName ?? t('app.request.child'),
              message: errorMessage(r.code),
            })}
          />
        ))}
      </Screen>
    );
  }
  const err = submit.error && submit.error.message !== 'location' ? submit.error : null;
  const rejected = (metaOf(err).rejected as Array<{ code: string }> | undefined) ?? [];
  return (
    <Screen
      testID="request-screen"
      footer={
        <Button
          testID="confirm-request"
          title={
            chosen.length === 0
              ? t('app.request.chooseOne')
              : t('app.request.requestFor', { count: chosen.length })
          }
          variant="accent"
          loading={submit.isPending}
          disabled={chosen.length === 0}
          onPress={() => submit.mutate()}
          accessibilityHint={t('app.request.hint')}
        />
      }
    >
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={t('common.back')}
        hitSlop={14}
        onPress={() => (router.canGoBack() ? router.back() : router.replace('/home'))}
        style={{ flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 4 }}
      >
        <View style={{ transform: [{ scaleX: I18nManager.isRTL ? -1 : 1 }] }}>
          <Icon name="back" size={14} strokeWidth={2.5} color={c.primary} />
        </View>
        <Text style={{ fontSize: 14, fontWeight: '700', color: c.primary }}>
          {t('common.back')}
        </Text>
      </Pressable>
      <View style={{ gap: 4 }}>
        <Text variant="title" accessibilityRole="header">
          {t('app.request.title')}
        </Text>
        <Text variant="muted">{t('app.request.choose')}</Text>
      </View>
      {err && (
        <Banner
          tone="danger"
          message={
            codeOf(err) === 'DUPLICATE_ACTIVE_REQUEST' ||
            rejected[0]?.code === 'DUPLICATE_ACTIVE_REQUEST'
              ? errorMessage('DUPLICATE_ACTIVE_REQUEST')
              : messageFor(err)
          }
        />
      )}
      {locationIssue && <Banner tone="warning" message={locationIssue} />}
      {kids.length === 0 && <Banner tone="info" message={t('app.request.noneOpen')} />}
      <View style={{ gap: 10 }}>
        {here.map((k) => {
          const open = kids.includes(k);
          const on = open && isOn(k.studentId);
          return (
            <Pressable
              key={k.studentId}
              accessibilityRole="checkbox"
              accessibilityLabel={t('app.request.include', { name: k.firstName })}
              accessibilityState={{ checked: on, disabled: !open }}
              disabled={!open}
              onPress={() => setSelected((s) => ({ ...s, [k.studentId]: !on }))}
              style={{
                flexDirection: 'row',
                alignItems: 'center',
                gap: 12,
                minHeight: 64,
                paddingHorizontal: 14,
                paddingVertical: 12,
                borderRadius: 16,
                borderWidth: 1.5,
                borderStyle: open ? 'solid' : 'dashed',
                borderColor: on ? c.primary : c.border,
                backgroundColor: on ? c.rowSelected : c.surface,
              }}
            >
              <CheckMark on={on} />
              <View style={{ opacity: open ? 1 : 0.55 }}>
                <Avatar name={nameOf(k)} index={all.indexOf(k)} size={40} />
              </View>
              <View style={{ flex: 1, gap: 2 }}>
                <Text style={{ fontWeight: '700', color: open ? c.text : c.textMuted }}>
                  {nameOf(k)}
                </Text>
                <Text variant="small" style={{ fontWeight: '600' }}>
                  {open
                    ? `${k.className}${k.sectionName ? ` ${k.sectionName}` : ''}`
                    : k.activeRequest
                      ? labels.pickupState[k.activeRequest.state]
                      : errorMessage(k.pickup.reasonCode)}
                </Text>
              </View>
            </Pressable>
          );
        })}
      </View>
      {kids.length > 1 && <Banner tone="brand" message={t('app.request.eachChild')} />}
      <Field
        testID="request-note"
        label={t('app.request.note')}
        value={note}
        onChangeText={setNote}
        maxLength={200}
        placeholder={t('app.request.notePlaceholder')}
      />
      {needsLocation && <Text variant="small">{t('app.request.nearby')}</Text>}
    </Screen>
  );
}
