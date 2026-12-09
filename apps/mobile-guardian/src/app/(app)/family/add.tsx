import * as Clipboard from 'expo-clipboard';
import { router } from 'expo-router';
import { useState, type ReactNode } from 'react';
import { Pressable, Share, View } from 'react-native';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import {
  type GuardianInvitationCreated,
  type LicenseValidityMode,
  type Relationship,
} from '@homebell/contracts';
import { formatDate, labels, t, toAsciiDigits } from '@homebell/copy';
import { keys, messageFor, useIdempotencyKey } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { useSignInMethod } from '@/features/sign-in-code';
import { defaultCountry, isValidPhone, toE164 } from '@/features/phone';
import {
  Banner,
  Button,
  Card,
  CheckMark,
  Chip,
  Field,
  LoadingView,
  Screen,
  Text,
} from '@/ui/components';
import { Header } from '@/ui/header';
import { QrCode } from '@/ui/qr-code';
import { PhoneField } from '@/ui/phone-field';
import { useTheme } from '@/ui/theme';

const MODES: LicenseValidityMode[] = ['permanent', 'temporary', 'valid_until_date', 'one_time'];
const RELS: Relationship[] = [
  'spouse',
  'parent',
  'grandparent',
  'driver',
  'nanny',
  'aunt_uncle',
  'sibling',
  'family_friend',
  'other',
];

/** Buy a license (store billing, ADR-0005) → invite → share the single-use code. */
export default function AddGuardianScreen() {
  const { client, billing } = useServices();
  const { limited, signOut } = useSession();
  const { method } = useSignInMethod();
  const { c } = useTheme();
  const qc = useQueryClient();
  const idemBuy = useIdempotencyKey();
  const idemInvite = useIdempotencyKey();
  const [fullName, setFullName] = useState('');
  const [phone, setPhone] = useState('');
  const [country, setCountry] = useState(defaultCountry);
  const [relationship, setRelationship] = useState<Relationship>('spouse');
  const [mode, setMode] = useState<LicenseValidityMode>('permanent');
  const [days, setDays] = useState('7');
  const [until, setUntil] = useState('');
  const [schoolId, setSchoolId] = useState<string | null>(null);
  const [picked, setPicked] = useState<Record<string, boolean>>({});
  const [done, setDone] = useState<GuardianInvitationCreated | null>(null);
  const [purchaseNote, setPurchaseNote] = useState<string | null>(null);

  const children = useQuery({
    queryKey: keys.children,
    queryFn: () => unwrap(client.GET('/v1/me/children')),
    enabled: !limited,
  });
  // The purchase-only session may not read /v1/me/children; it gets only what an invitation needs.
  const options = useQuery({
    queryKey: keys.inviteOptions,
    queryFn: () => unwrap(client.GET('/v1/me/invitation-options')),
    enabled: limited,
  });
  const seats = useQuery({
    queryKey: keys.seats,
    queryFn: () => unwrap(client.GET('/v1/me/license-seats')),
  });
  const schools = options.data?.schools ?? [];
  const tenant = limited
    ? (schools.find((s) => s.tenantId === schoolId) ??
      schools.find((s) => s.canPurchaseSeats) ??
      schools[0])
    : (children.data?.tenants.find((x) => x.kind === 'primary' && x.canPurchaseSeats) ??
      children.data?.tenants.find((x) => x.kind === 'primary'));
  const tenantId = tenant?.tenantId;
  const seat = seats.data?.items.find((s) => s.state === 'available' && s.tenantId === tenantId);
  const kids = limited
    ? (schools.find((s) => s.tenantId === tenantId)?.children ?? [])
    : (children.data?.items ?? []).filter((k) => k.tenantId === tenantId && k.myRole === 'primary');

  const buy = useMutation({
    mutationFn: async () => {
      setPurchaseNote(null);
      const intent = await unwrap(
        client.POST('/v1/me/license-purchases', {
          params: { header: { 'Idempotency-Key': idemBuy.key() } },
          body: { tenantId: tenantId!, provider: billing.provider },
        }),
      );
      const outcome = await billing.purchase(intent);
      if (outcome.status === 'cancelled') return 'cancelled' as const;
      if (outcome.status !== 'purchased') throw new Error('store');
      const r = await unwrap(
        client.POST('/v1/me/license-purchases/{intentId}/complete', {
          params: {
            path: { intentId: intent.intentId },
            header: { 'Idempotency-Key': `${idemBuy.key()}-complete` },
          },
          body: {
            purchaseToken: outcome.purchaseToken,
            productId: outcome.productId,
            orderId: outcome.orderId,
          },
        }),
      );
      return r.state;
    },
    onSuccess: (state) => {
      idemBuy.next();
      if (state === 'pending') setPurchaseNote(t('app.add.pending'));
      void qc.invalidateQueries({ queryKey: keys.seats });
    },
  });
  const studentIds = kids.filter((k) => picked[k.studentId] ?? true).map((k) => k.studentId);
  const invite = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/guardian-invitations', {
          params: { header: { 'Idempotency-Key': idemInvite.key() } },
          body: {
            tenantId: tenantId!,
            seatId: seat!.id,
            fullName: fullName.trim(),
            phone: toE164(phone, country),
            relationship,
            studentIds,
            validity: {
              mode,
              durationDays: mode === 'temporary' ? Number(days) : undefined,
              validUntil: mode === 'valid_until_date' ? until : undefined,
            },
          },
        }),
      ),
    onSuccess: (r) => {
      idemInvite.next();
      setDone(r);
      void qc.invalidateQueries({ queryKey: ['me'] });
    },
  });

  if (seats.isPending || (limited ? options.isPending : children.isPending)) return <LoadingView />;
  if (done) {
    const share = () =>
      Share.share({
        message: t('app.add.shareMessage', { link: done.deepLink, code: done.code }),
      });
    return (
      <Screen testID="invite-created">
        <Text variant="title" accessibilityRole="header">
          {t('app.add.ready')}
        </Text>
        <Text variant="muted">
          {t('app.add.shareWith', {
            name: done.guardian.fullName,
            phone: done.guardian.maskedPhone,
            date: formatDate(done.expiresAt),
          })}
        </Text>
        <View
          style={{
            padding: 20,
            borderRadius: 20,
            backgroundColor: c.primarySoft,
            alignItems: 'center',
          }}
        >
          <Text
            testID="invite-code"
            style={{ fontSize: 32, fontWeight: '700', letterSpacing: 4, color: c.text }}
            selectable
          >
            {done.code.slice(0, 5)}-{done.code.slice(5)}
          </Text>
        </View>
        {method === 'school_code' && (
          <>
            <Text style={{ textAlign: 'center' }}>{t('app.add.orScan')}</Text>
            <QrCode value={done.deepLink} size={200} label={t('app.add.qrLabel')} />
          </>
        )}
        <Button title={t('app.add.share')} onPress={share} />
        <Button
          title={t('app.add.copy')}
          variant="secondary"
          onPress={() => void Clipboard.setStringAsync(done.code)}
        />
        {limited ? (
          <Button title={t('app.add.doneSignOut')} variant="ghost" onPress={() => signOut()} />
        ) : (
          <Button
            title={t('common.done')}
            variant="ghost"
            onPress={() => router.replace('/account')}
          />
        )}
      </Screen>
    );
  }
  const err = buy.error ?? invite.error ?? options.error;
  const valid =
    !!seat &&
    fullName.trim() &&
    isValidPhone(toE164(phone, country)) &&
    studentIds.length > 0 &&
    (mode !== 'valid_until_date' || /^\d{4}-\d{2}-\d{2}$/.test(until));
  return (
    <Screen
      testID="add-guardian-screen"
      // A purchase-only session has no other screen, so leaving it signs out.
      header={
        <Header title={t('app.add.title')} onBack={limited ? () => void signOut() : undefined} />
      }
      footer={
        <>
          <Button
            testID="send-invitation"
            title={t('app.add.create')}
            loading={invite.isPending}
            disabled={!valid}
            onPress={() => invite.mutate()}
            style={{ borderRadius: 16 }}
          />
          <Text variant="small" style={{ textAlign: 'center' }}>
            {t('app.add.schoolCanBlock')}
          </Text>
        </>
      }
    >
      {limited && (
        <Banner tone="info" title={t('app.add.limitedTitle')} message={t('app.add.limitedNote')} />
      )}
      {err && (
        <Banner
          tone="danger"
          message={buy.error?.message === 'store' ? t('app.add.storeFailed') : messageFor(err)}
        />
      )}
      {purchaseNote && <Banner tone="warning" message={purchaseNote} />}
      {limited && schools.length > 1 && (
        <Group label={t('app.add.school')}>
          <View
            style={chips}
            accessibilityRole="radiogroup"
            accessibilityLabel={t('app.add.school')}
          >
            {schools.map((s) => (
              <Chip
                key={s.tenantId}
                label={s.tenantName}
                selected={s.tenantId === tenantId}
                disabled={buy.isPending || invite.isPending}
                onPress={() => setSchoolId(s.tenantId)}
              />
            ))}
          </View>
        </Group>
      )}
      {!seat && (
        <Card>
          <Text variant="heading">{t('app.add.licenseNeeded')}</Text>
          <Text variant="muted" style={{ fontSize: 13 }}>
            {t('app.add.licenseNote')}
          </Text>
          <Button
            testID="buy-seat"
            title={t('app.add.buy', {
              store:
                billing.provider === 'apple_app_store'
                  ? t('app.add.appStore')
                  : t('app.add.googlePlay'),
            })}
            size="md"
            loading={buy.isPending}
            disabled={!tenantId || (tenant && !tenant.canPurchaseSeats)}
            onPress={() => buy.mutate()}
          />
          {tenant && !tenant.canPurchaseSeats && (
            <Text variant="small">{t('app.add.noPurchase', { school: tenant.tenantName })}</Text>
          )}
        </Card>
      )}
      <View style={{ gap: 14, opacity: seat ? 1 : 0.5 }}>
        <Field
          testID="guardian-name"
          label={t('app.add.fullName')}
          value={fullName}
          onChangeText={setFullName}
          editable={!!seat}
          style={{ minHeight: 48, fontSize: 15 }}
        />
        <PhoneField
          testID="guardian-phone"
          label={t('app.add.mobile')}
          value={phone}
          onChange={setPhone}
          country={country}
          onCountry={setCountry}
          editable={!!seat}
          hint={t('app.add.numberHint')}
        />
        <Group label={t('app.add.relation')}>
          <View
            style={chips}
            accessibilityRole="radiogroup"
            accessibilityLabel={t('app.add.relation')}
          >
            {RELS.map((r) => (
              <Chip
                key={r}
                label={labels.relationship[r]}
                selected={relationship === r}
                disabled={!seat}
                onPress={() => setRelationship(r)}
              />
            ))}
          </View>
        </Group>
        {kids.length > 0 && (
          <Group label={t('app.add.children')}>
            {kids.map((k) => {
              const on = picked[k.studentId] ?? true;
              return (
                <Pressable
                  key={k.studentId}
                  accessibilityRole="checkbox"
                  accessibilityLabel={t('app.add.allowPickup', { name: k.firstName })}
                  accessibilityState={{ checked: on, disabled: !seat }}
                  disabled={!seat}
                  hitSlop={{ top: 4, bottom: 4 }}
                  onPress={() => setPicked((p) => ({ ...p, [k.studentId]: !on }))}
                  style={{ flexDirection: 'row', alignItems: 'center', gap: 10, minHeight: 36 }}
                >
                  <CheckMark on={on} size={20} />
                  <Text style={{ fontSize: 14, fontWeight: '600' }}>
                    {k.preferredName ?? k.firstName} · {k.className}
                    {k.sectionName ? ` ${k.sectionName}` : ''}
                  </Text>
                </Pressable>
              );
            })}
          </Group>
        )}
        <Group label={t('app.add.access')}>
          <View
            style={chips}
            accessibilityRole="radiogroup"
            accessibilityLabel={t('app.add.access')}
          >
            {MODES.map((m) => (
              <Chip
                key={m}
                label={labels.validityMode[m]}
                selected={mode === m}
                disabled={!seat}
                onPress={() => setMode(m)}
              />
            ))}
          </View>
        </Group>
        {mode === 'temporary' && (
          <Field
            label={t('app.add.days')}
            value={days}
            onChangeText={(v) => setDays(toAsciiDigits(v).replace(/\D/g, '').slice(0, 2))}
            keyboardType="number-pad"
          />
        )}
        {mode === 'valid_until_date' && (
          <Field
            label={t('app.add.lastDay')}
            value={until}
            onChangeText={setUntil}
            placeholder="2027-01-15"
          />
        )}
        {mode === 'one_time' && <Text variant="small">{t('app.add.oneTime')}</Text>}
      </View>
      {seat && (
        <Banner
          tone="success"
          message={t(
            method === 'school_code' ? 'app.add.usesLicenseCode' : 'app.add.usesLicenseOtp',
            {
              date: formatDate(seat.termEndsAt),
            },
          )}
        />
      )}
      {!limited && <Text variant="small">{t('app.add.changeLater')}</Text>}
    </Screen>
  );
}

const chips = { flexDirection: 'row', flexWrap: 'wrap', gap: 6 } as const;

function Group({ label, children }: { label: string; children: ReactNode }) {
  const { c } = useTheme();
  return (
    <View style={{ gap: 6 }}>
      <Text style={{ fontSize: 13, fontWeight: '600', color: c.textMuted }}>{label}</Text>
      {children}
    </View>
  );
}
