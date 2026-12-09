import { router } from 'expo-router';
import { useState } from 'react';
import { View } from 'react-native';
import { useMutation, useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { errorMessage, formatTime, t } from '@homebell/copy';
import { codeOf, messageFor, metaOf } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { useSignInMethod } from '@/features/sign-in-code';
import { offeredLanguages } from '@/features/language';
import { LanguagePicker } from '@/features/language-picker';
import { defaultCountry, isValidPhone, toE164 } from '@/features/phone';
import { Banner, Button, ErrorView, LoadingView, Logo, Screen, Text } from '@/ui/components';
import { PhoneField } from '@/ui/phone-field';

/** First screen. How guardians sign in depends on the deployment: SMS code, or a code from the school (ADR-0021). */
export default function Welcome() {
  const { method, error, refetch } = useSignInMethod();
  if (method === 'school_code') return <SchoolCodeWelcome />;
  if (method === 'otp') return <OtpWelcome />;
  if (!error) return <LoadingView label={t('app.welcome.starting')} />;
  return (
    <Screen surface>
      <ErrorView message={messageFor(error)} onRetry={() => void refetch()} />
    </Screen>
  );
}

function Brand() {
  return (
    <View style={{ alignItems: 'center', gap: 10, paddingTop: 36 }}>
      <Logo />
      <Text accessibilityRole="header" style={{ fontSize: 26, fontWeight: '800' }}>
        HomeBell
      </Text>
      <Text variant="muted" style={{ fontSize: 15, textAlign: 'center' }}>
        {t('app.welcome.tagline')}
      </Text>
    </View>
  );
}

function SignedOutNotice() {
  const { signOutReason } = useSession();
  if (!signOutReason) return null;
  return (
    <Banner
      tone={signOutReason === 'DEVICE_REVOKED' ? 'warning' : 'info'}
      title={t('app.welcome.signedOut')}
      message={errorMessage(signOutReason)}
    />
  );
}

function SchoolCodeWelcome() {
  const { secureStore } = useServices();
  const waiting = useQuery({
    queryKey: ['claim-waiting'],
    queryFn: async () => !!(await secureStore.get('hb.claimToken')),
    networkMode: 'always',
    staleTime: 0,
    gcTime: 0,
  });
  return (
    <Screen testID="welcome-screen" surface contentStyle={{ paddingHorizontal: 24, gap: 18 }}>
      <Brand />
      <LanguagePicker codes={offeredLanguages()} title={false} />
      <SignedOutNotice />
      {waiting.data && (
        <Button
          testID="resume-claim"
          title={t('app.welcome.checkInvitation')}
          onPress={() => router.push('/waiting')}
        />
      )}
      <Text style={{ fontSize: 18, lineHeight: 26 }}>{t('app.welcome.scanAtSchool')}</Text>
      <Text style={{ fontSize: 18, lineHeight: 26 }}>{t('app.welcome.orType')}</Text>
      <Button
        testID="have-code"
        title={t('app.welcome.haveCode')}
        variant={waiting.data ? 'secondary' : 'primary'}
        onPress={() => router.push('/enter-code')}
      />
      <Button
        testID="start-invite"
        title={t('app.welcome.familyInvitation')}
        variant="secondary"
        onPress={() => router.push('/invite')}
      />
      <View style={{ flex: 1 }} />
      <Text style={{ textAlign: 'center' }}>{t('app.welcome.noCode')}</Text>
      <Text variant="small" style={{ textAlign: 'center', fontSize: 11 }}>
        {t('app.welcome.poweredBy')}
      </Text>
    </Screen>
  );
}

/** Mobile number, then the code screen. Invited guardians enter with their code instead. */
function OtpWelcome() {
  const { client } = useServices();
  const [phone, setPhone] = useState(flow.phone);
  const [country, setCountry] = useState(defaultCountry);
  const send = useMutation({
    mutationFn: (e164: string) =>
      unwrap(client.POST('/v1/auth/otp/send', { body: { phone: e164, purpose: 'login' } })),
    onSuccess: (challenge, e164) => {
      flow.phone = e164;
      flow.challenge = challenge;
      router.push('/verify');
    },
  });
  const e164 = toE164(phone, country);
  const valid = isValidPhone(e164);
  const err = send.error;
  return (
    <Screen testID="welcome-screen" surface contentStyle={{ paddingHorizontal: 24, gap: 18 }}>
      <Brand />
      <LanguagePicker codes={offeredLanguages()} title={false} />
      <SignedOutNotice />
      <PhoneField
        testID="phone-input"
        label={t('app.welcome.mobileNumber')}
        value={phone}
        onChange={setPhone}
        country={country}
        onCountry={setCountry}
        hint={t('app.welcome.numberHint')}
      />
      {err && (
        <Banner
          tone="danger"
          message={
            codeOf(err) === 'OTP_LOCKED' && metaOf(err).lockedUntil
              ? t('app.welcome.tryAfter', {
                  message: messageFor(err),
                  time: formatTime(String(metaOf(err).lockedUntil)),
                })
              : messageFor(err)
          }
        />
      )}
      <Button
        testID="send-code"
        title={t('app.welcome.sendCode')}
        loading={send.isPending}
        disabled={!valid}
        onPress={() => send.mutate(e164)}
      />
      <Button
        testID="start-invite"
        title={t('app.welcome.invitationCode')}
        variant="ghost"
        onPress={() => router.push('/invite')}
      />
      <View style={{ flex: 1 }} />
      <Text variant="small" style={{ textAlign: 'center' }}>
        {t('app.welcome.otpNote')}
      </Text>
      <Text variant="small" style={{ textAlign: 'center', fontSize: 11 }}>
        {t('app.welcome.poweredBy')}
      </Text>
    </Screen>
  );
}
