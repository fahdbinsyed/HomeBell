import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatDate, formatList, labels, t, toAsciiDigits } from '@homebell/copy';
import { messageFor, useIdempotencyKey } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { useSignInMethod } from '@/features/sign-in-code';
import { defaultCountry, isValidPhone, toE164 } from '@/features/phone';
import {
  Banner,
  Button,
  Card,
  ErrorView,
  Field,
  LoadingView,
  OtpField,
  Screen,
  Text,
} from '@/ui/components';
import { Header } from '@/ui/header';
import { PhoneField } from '@/ui/phone-field';

/**
 * Invitation redemption (brief §8.3). Reached from the code screen or a deep link:
 * homebell://invite/CODE, https://homebell.app/invite/CODE (Android App Links / iOS Universal Links).
 * With SMS, the OTP goes ONLY to the invited number. With school codes, the inviter (or the school) then approves
 * this phone (ADR-0021).
 */
export default function RedeemInvitation() {
  const { code: raw } = useLocalSearchParams<{ code: string }>();
  const code = toAsciiDigits(String(raw ?? ''))
    .toUpperCase()
    .replace(/[^0-9A-Z]/g, '');
  const { client, device, secureStore } = useServices();
  const { method, error: methodError, refetch: refetchMethod } = useSignInMethod();
  const schoolCodes = method === 'school_code';
  const { status, signIn, signOut, limited } = useSession();
  const idem = useIdempotencyKey();
  const [phone, setPhone] = useState('');
  const [country, setCountry] = useState(defaultCountry);
  const [fullName, setFullName] = useState('');
  const [otp, setOtp] = useState('');
  const [challengeId, setChallengeId] = useState<string | null>(null);

  const preview = useQuery({
    queryKey: ['invite', code],
    queryFn: () => unwrap(client.POST('/v1/invitations/lookup', { body: { code } })),
    retry: false,
    enabled: code.length >= 10,
  });
  const claim = useMutation({
    mutationFn: async () => {
      const r = await unwrap(
        client.POST('/v1/invitations/{invitationId}/claim', {
          params: { path: { invitationId: preview.data!.invitationId } },
          body: {
            code,
            phone: toE164(phone, country),
            device: await device.getDeviceInfo(),
            fullName: fullName.trim() || undefined,
          },
        }),
      );
      await secureStore.set('hb.claimToken', r.claimToken);
      router.replace('/waiting');
    },
  });
  const addHere = useMutation({
    mutationFn: () => unwrap(client.POST('/v1/me/invitation-claims', { body: { code } })),
  });
  const sendOtp = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/invitations/{invitationId}/otp', {
          params: { path: { invitationId: preview.data!.invitationId } },
          body: { code, phone: toE164(phone, country) },
        }),
      ),
    onSuccess: (c) => setChallengeId(c.challengeId),
  });
  const redeem = useMutation({
    mutationFn: async () =>
      unwrap(
        client.POST('/v1/invitations/{invitationId}/redeem', {
          params: {
            path: { invitationId: preview.data!.invitationId },
            header: { 'Idempotency-Key': idem.key() },
          },
          body: {
            challengeId: challengeId!,
            otpCode: otp,
            device: await device.getDeviceInfo(),
            fullName: fullName.trim() || undefined,
          },
        }),
      ),
    onSuccess: async (r) => {
      if (r.outcome === 'authenticated') {
        await signIn(r.tokens, r.me);
        router.replace('/');
      } else if (r.outcome === 'device_conflict') {
        flow.conflict = r.conflict;
        router.replace('/device-conflict');
      }
    },
  });

  if (status === 'loading') return <LoadingView />;
  if (methodError && !method)
    return (
      <Screen header={<Header title={t('app.invite.accept')} />}>
        <ErrorView message={messageFor(methodError)} onRetry={() => void refetchMethod()} />
      </Screen>
    );
  if (!method) return <LoadingView />;
  if (status === 'signedIn' && schoolCodes && !limited) {
    const back = () => router.replace('/');
    return (
      <Screen
        testID="add-invite-screen"
        header={<Header title={t('app.invite.accept')} onBack={back} />}
        footer={
          addHere.isSuccess || preview.error ? undefined : (
            <Button
              testID="invite-add"
              title={t('app.invite.addToAccount')}
              loading={addHere.isPending || preview.isPending}
              onPress={() => addHere.mutate()}
            />
          )
        }
      >
        {addHere.isSuccess ? (
          <>
            <Banner
              tone="success"
              title={t('app.invite.waiting')}
              message={t('app.invite.waitingNote')}
            />
            <Button title={t('common.done')} onPress={back} />
          </>
        ) : (
          <>
            {preview.data && (
              <Text variant="title">
                {t('app.invite.invitedYou', { name: preview.data.inviterFirstName })}
              </Text>
            )}
            <Text style={{ fontSize: 17, lineHeight: 24 }}>{t('app.invite.mustBeYours')}</Text>
            {!!(addHere.error ?? preview.error) && (
              <Banner tone="danger" message={messageFor(addHere.error ?? preview.error)} />
            )}
          </>
        )}
      </Screen>
    );
  }
  if (status === 'signedIn') {
    return (
      <Screen>
        <Banner
          tone="info"
          title={t('app.invite.alreadySignedIn')}
          message={t('app.invite.alreadySignedInNote')}
        />
        <Button title={t('common.signOut')} variant="secondary" onPress={() => signOut()} />
        <Button title={t('common.back')} variant="ghost" onPress={() => router.replace('/')} />
      </Screen>
    );
  }
  if (preview.isPending) return <LoadingView label={t('app.invite.checking')} />;
  if (preview.error)
    return (
      <Screen>
        <ErrorView message={messageFor(preview.error)} />
        <Button
          title={t('app.invite.differentCode')}
          variant="secondary"
          onPress={() => router.replace('/invite')}
        />
      </Screen>
    );
  const p = preview.data;
  const err = claim.error ?? sendOtp.error ?? redeem.error;
  return (
    <Screen testID="redeem-invite-screen" header={<Header title={t('app.invite.accept')} />}>
      <Text variant="title">{t('app.invite.invitedYou', { name: p.inviterFirstName })}</Text>
      <Card>
        <Text variant="label">{p.tenantName}</Text>
        <Text>
          {t('app.invite.pickupFor', {
            children: formatList(p.studentFirstNames),
            relationship: labels.relationship[p.relationship].toLowerCase(),
          })}
        </Text>
        {p.validity && (
          <Text variant="muted">
            {p.validity.durationDays
              ? t('app.invite.accessDays', {
                  mode: labels.validityMode[p.validity.mode],
                  count: p.validity.durationDays,
                })
              : t('app.invite.access', { mode: labels.validityMode[p.validity.mode] })}
          </Text>
        )}
        <Text variant="small">
          {t('app.invite.expires', { date: formatDate(p.expiresAt), phone: p.maskedPhone })}
        </Text>
      </Card>
      {err && <Banner tone="danger" message={messageFor(err)} />}
      {!challengeId ? (
        <>
          <PhoneField
            testID="invite-phone"
            label={t('app.invite.confirmNumber')}
            value={phone}
            onChange={setPhone}
            country={country}
            onCountry={setCountry}
            hint={t('app.invite.mustMatch', { phone: p.maskedPhone })}
          />
          <Field
            label={t('app.invite.yourName')}
            value={fullName}
            onChangeText={setFullName}
            autoComplete="name"
          />
          <Button
            testID="invite-send-code"
            title={schoolCodes ? t('app.invite.accept') : t('app.invite.sendCode')}
            loading={claim.isPending || sendOtp.isPending}
            disabled={!isValidPhone(toE164(phone, country))}
            onPress={() => (schoolCodes ? claim.mutate() : sendOtp.mutate())}
          />
          {schoolCodes && <Text>{t('app.invite.thenApproves', { name: p.inviterFirstName })}</Text>}
        </>
      ) : (
        <>
          <OtpField testID="invite-otp" value={otp} onChange={setOtp} />
          <Button
            testID="invite-redeem"
            title={t('app.invite.accept')}
            loading={redeem.isPending}
            disabled={otp.length !== 6}
            onPress={() => redeem.mutate()}
          />
        </>
      )}
      <Text variant="small">{t('app.invite.ownAccount')}</Text>
    </Screen>
  );
}
